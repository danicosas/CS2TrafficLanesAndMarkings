using System;
using System.Globalization;
using System.Text;
using Colossal.Mathematics;
using Game.Net;
using Unity.Collections;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>What a line style paints; which settings a style has follows from it
    /// (<see cref="LineLooks"/>).</summary>
    public enum LinePattern
    {
        Solid,
        Dashed,
        DoubleSolid,
        SolidDashed,
        DoubleDashed,
        UnevenDashed,
        SharkTeeth,
        ZigZag,
        Curb,
        Pavement,
        /// <summary>No paint: objects along the line.</summary>
        Objects,
    }

    /// <summary>
    /// What a <see cref="MarkingLineLook"/> can hold for each <see cref="MarkingStyle"/>: the settings
    /// the style has, with the values it is drawn with when the player changes nothing, the limits,
    /// and a look as text, for files and for the panel. The settings and limits are those of the first
    /// game's Intersection Marking Tool. It has no upper limits for lengths; those here keep a picture
    /// of the pattern sharp. Main thread, apart from <see cref="LineEnds"/>.
    /// </summary>
    public static class LineLooks
    {
        // Paint as the game's own line meshes have it, measured in their texture
        // (LaneLine_BaseColor), and as TLM's own pictures have it (tools/make-line-pictures.py).
        private const uint kGameWhite = 0xB8B8B7FF;
        private const uint kGameWhiteThick = 0xBFBFBEFF;
        private const uint kGameYellow = 0xBBA164FF;
        private const uint kWhite = 0xAAA7A5FF;
        private const uint kYellow = 0xC09544FF;
        private const uint kBlue = 0x38648AFF;
        private const uint kStone = 0x676562FF;
        private const uint kConcrete = 0x97948FFF;

        /// <summary>Its settings and their own values, by MarkingStyle value.</summary>
        private static readonly (LinePattern pattern, MarkingLineLook look)[] kStyles = CreateStyles();

        private static (LinePattern, MarkingLineLook)[] CreateStyles()
        {
            var styles = new (LinePattern, MarkingLineLook)[Enum.GetValues(typeof(MarkingStyle)).Length];
            // The game's lines are 20 cm wide; one of its meshes is 12 m long and has one, two or
            // four dashes.
            styles[(int)MarkingStyle.Solid] = Solid(kGameWhite, 200);
            styles[(int)MarkingStyle.YellowSolid] = Solid(kGameYellow, 200);
            styles[(int)MarkingStyle.WhiteSolidThick] = Solid(kGameWhiteThick, 570);
            styles[(int)MarkingStyle.StopLine] = Solid(kGameWhiteThick, 570);
            styles[(int)MarkingStyle.Dashed] = Dashed(kGameWhite, 200, 2000, 4000);
            styles[(int)MarkingStyle.DashedDense] = Dashed(kGameWhite, 200, 2000, 1000);
            styles[(int)MarkingStyle.DashedLong] = Dashed(kGameWhite, 200, 4000, 8000);
            styles[(int)MarkingStyle.YellowDashed] = Dashed(kGameYellow, 200, 4000, 8000);
            styles[(int)MarkingStyle.DoubleSolid] = Double(LinePattern.DoubleSolid, kGameWhite, 200, 370, (LineSetting.Alignment, 0));
            styles[(int)MarkingStyle.YellowDoubleSolid] = Double(LinePattern.DoubleSolid, kGameYellow, 200, 360, (LineSetting.Alignment, 0));
            styles[(int)MarkingStyle.YellowSolidDashed] = Double(LinePattern.SolidDashed, kGameYellow, 200, 360,
                (LineSetting.Dash, 4000), (LineSetting.Gap, 8000), (LineSetting.SolidInCentre, 0), (LineSetting.Invert, 0));
            // Nine teeth in 12 m.
            styles[(int)MarkingStyle.SharkTeeth] = Make(LinePattern.SharkTeeth, kGameWhite,
                (LineSetting.ToothBase, 640), (LineSetting.ToothHeight, 570), (LineSetting.ToothGap, 690), (LineSetting.ToothAngle, 0), (LineSetting.Invert, 0));

            styles[(int)MarkingStyle.G87Solid] = Solid(kWhite, 100);
            styles[(int)MarkingStyle.G87Yellow] = Solid(kYellow, 100);
            styles[(int)MarkingStyle.G87BlueSolid] = Solid(kBlue, 100);
            styles[(int)MarkingStyle.G87Dashed] = Dashed(kWhite, 100, 1000, 1000);
            styles[(int)MarkingStyle.G87YellowDashed] = Dashed(kYellow, 100, 1000, 1000);
            styles[(int)MarkingStyle.G87BlueDashed] = Dashed(kBlue, 100, 1000, 1000);
            styles[(int)MarkingStyle.Curb] = Make(LinePattern.Curb, kStone, (LineSetting.Width, 200));

            // The Intersection Marking Tool's styles, with its sizes, in the game's white.
            styles[(int)MarkingStyle.SolidDashed] = Double(LinePattern.SolidDashed, kGameWhite, 150, 300,
                (LineSetting.Dash, 1500), (LineSetting.Gap, 1500), (LineSetting.SolidInCentre, 0), (LineSetting.Invert, 0));
            styles[(int)MarkingStyle.DoubleDashed] = Double(LinePattern.DoubleDashed, kGameWhite, 150, 300,
                (LineSetting.Dash, 1500), (LineSetting.Gap, 1500), (LineSetting.Alignment, 0));
            styles[(int)MarkingStyle.UnevenDashed] = Double(LinePattern.UnevenDashed, kGameWhite, 150, 300,
                (LineSetting.Dash, 1500), (LineSetting.SecondDash, 3000), (LineSetting.Gap, 1500), (LineSetting.Alignment, 0), (LineSetting.Invert, 0));
            styles[(int)MarkingStyle.ZigZag] = Make(LinePattern.ZigZag, kGameWhite,
                (LineSetting.Width, LineEnds.kZigZagWidthMm), (LineSetting.Step, 2000), (LineSetting.Reach, LineEnds.kZigZagReachMm),
                (LineSetting.RightSide, 0), (LineSetting.FromOutside, 0));
            styles[(int)MarkingStyle.Pavement] = Make(LinePattern.Pavement, kConcrete, (LineSetting.Width, 300), (LineSetting.Height, 300));

            // Its lines of objects, with what its objects have by themselves.
            styles[(int)MarkingStyle.Props] = Objects(true, true, true);
            styles[(int)MarkingStyle.Trees] = Objects(true, true, false);
            styles[(int)MarkingStyle.Decals] = Objects(true, false, true,
                (LineSetting.DecalWidth, 0), (LineSetting.DecalLength, 0), (LineSetting.DecalHeight, 0),
                (LineSetting.DecalTilesAcross, 100), (LineSetting.DecalTilesAlong, 100),
                // Its picture can be worn like paint.
                (LineSetting.Texture, 0), (LineSetting.Cracks, 0), (LineSetting.CracksScale, 100), (LineSetting.Voids, 0), (LineSetting.VoidsScale, 100));
            styles[(int)MarkingStyle.Network] = Objects(false, false, true,
                (LineSetting.Raise, 0), (LineSetting.RaiseTo, MarkingLineLook.kSame),
                (LineSetting.NetWidth, 100), (LineSetting.Repeat, 6400), (LineSetting.Flip, 0));
            return styles;
        }

        /// <param name="placed">Single objects, one after the other.</param>
        /// <param name="solid">They stand on the road and can lean.</param>
        /// <param name="coloured">The player can choose their colour.</param>
        private static (LinePattern, MarkingLineLook) Objects(bool placed, bool solid, bool coloured, params (LineSetting setting, int value)[] settings)
        {
            var look = new MarkingLineLook();
            look.Set(LineSetting.StartGap, 0);
            look.Set(LineSetting.EndGap, 0);
            look.Set(LineSetting.Shift, 0);
            look.Set(LineSetting.ShiftTo, MarkingLineLook.kSame);
            if (coloured)
            {
                look.Set(LineSetting.ColourChoice, 0);
                look.Set(LineSetting.Colour, -1);
            }
            if (placed)
            {
                look.Set(LineSetting.Every, 500);
                look.Set(LineSetting.ShiftOrder, 0);
                Range(ref look, LineSetting.Turn, 0);
                look.Set(LineSetting.FollowLine, 1);
                look.Set(LineSetting.Chance, 100);
                look.Set(LineSetting.Spread, 0);
                look.Set(LineSetting.Ends, 0);
                look.Set(LineSetting.LeastCount, 0);
                look.Set(LineSetting.MostCount, kMostObjects);
            }
            if (solid)
            {
                Range(ref look, LineSetting.Lean, 0);
                Range(ref look, LineSetting.Pitch, 0);
                look.Set(LineSetting.PitchOfLine, 0);
                Range(ref look, LineSetting.Raise, 0);
                Range(ref look, LineSetting.Size, 100);
            }
            foreach (var (setting, value) in settings) look.Set(setting, value);
            return (LinePattern.Objects, look);
        }

        // Its end and its order come right after its beginning (LineSetting).
        private static void Range(ref MarkingLineLook look, LineSetting from, int value)
        {
            look.Set(from, value);
            look.Set(from + 1, MarkingLineLook.kSame);
            look.Set(from + 2, 0);
        }

        private static (LinePattern, MarkingLineLook) Make(LinePattern pattern, uint colour, params (LineSetting setting, int value)[] settings)
        {
            var look = new MarkingLineLook();
            look.Set(LineSetting.Colour, unchecked((int)colour));
            foreach (var (setting, value) in settings) look.Set(setting, value);
            if (pattern != LinePattern.Curb && pattern != LinePattern.Pavement)
            {
                // All paint can be worn, and by itself is not.
                look.Set(LineSetting.Texture, 0);
                look.Set(LineSetting.Cracks, 0);
                look.Set(LineSetting.CracksScale, 100);
                look.Set(LineSetting.Voids, 0);
                look.Set(LineSetting.VoidsScale, 100);
            }
            return (pattern, look);
        }

        private static (LinePattern, MarkingLineLook) Solid(uint colour, int width) => Make(LinePattern.Solid, colour, (LineSetting.Width, width));

        private static (LinePattern, MarkingLineLook) Dashed(uint colour, int width, int dash, int gap)
            => Make(LinePattern.Dashed, colour, (LineSetting.Width, width), (LineSetting.Dash, dash), (LineSetting.Gap, gap));

        private static (LinePattern, MarkingLineLook) Double(LinePattern pattern, uint colour, int width, int spacing, params (LineSetting setting, int value)[] settings)
        {
            var (_, look) = Make(pattern, colour, settings);
            look.Set(LineSetting.SecondColour, 0);
            look.Set(LineSetting.Width, width);
            look.Set(LineSetting.Spacing, spacing);
            return (pattern, look);
        }

        // A style this version does not know is drawn as Solid (MarkingStyle).
        private static int Index(int style) => style >= 0 && style < kStyles.Length ? style : (int)MarkingStyle.Solid;

        public static int StyleCount => kStyles.Length;

        public static LinePattern PatternOf(int style) => kStyles[Index(style)].pattern;

        /// <summary>Every setting the style has, with the value it is drawn with by itself.</summary>
        public static MarkingLineLook DefaultsOf(int style) => kStyles[Index(style)].look;

        /// <summary>Only what makes a line of this style look different from the style: settings the
        /// style does not have, and values it has anyway, are left out. Looks that are drawn the same
        /// are equal, and one that is drawn as the style is the default.</summary>
        public static MarkingLineLook ForStyle(int style, MarkingLineLook look)
        {
            var result = new MarkingLineLook();
            if (look.IsDefault) return result;
            var own = DefaultsOf(style);
            // One cannot see through the raised strip.
            if (PatternOf(style) == LinePattern.Pavement && look.Has(LineSetting.Colour)) look.Set(LineSetting.Colour, look.Get(LineSetting.Colour) | 0xFF);
            for (int i = 0; i < MarkingLineLook.kSettings; i++)
            {
                var setting = (LineSetting)i;
                if (own.Has(setting) && look.Has(setting) && look.Get(setting) != own.Get(setting)) result.Set(setting, look.Get(setting));
            }
            // The size of what is not there.
            if (result.Get(LineSetting.Cracks) == 0) result.Clear(LineSetting.CracksScale);
            if (result.Get(LineSetting.Voids) == 0) result.Clear(LineSetting.VoidsScale);
            int colour = result.Has(LineSetting.Colour) ? result.Get(LineSetting.Colour) : own.Get(LineSetting.Colour);
            if (result.Get(LineSetting.SecondColour) == colour) result.Clear(LineSetting.SecondColour);
            if (PatternOf(style) == LinePattern.Objects)
            {
                result.modelType = look.modelType;
                result.modelName = look.modelName;
            }
            return result;
        }

        /// <summary>The value of one setting of a line of this style, its own where the player changed
        /// nothing.</summary>
        public static int Value(int style, in MarkingLineLook look, LineSetting setting)
            => look.Has(setting) ? look.Get(setting) : DefaultsOf(style).Get(setting);

        /// <summary>A look the player just set for a line painted in these styles (its parts can
        /// differ), without the values all of them have by themselves. Values for settings of other
        /// styles stay, for when the line gets another style.</summary>
        public static MarkingLineLook Tidy(MarkingLineLook look, params int[] styles)
        {
            for (int i = 0; i < MarkingLineLook.kSettings; i++)
            {
                var setting = (LineSetting)i;
                if (!look.Has(setting)) continue;
                bool known = false, same = true;
                foreach (int style in styles)
                {
                    var own = DefaultsOf(style);
                    if (!own.Has(setting)) continue;
                    known = true;
                    same &= look.Get(setting) == own.Get(setting);
                }
                if (known && same) look.Clear(setting);
            }
            return look;
        }

        /// <summary>Only how worn a line of this style looks; the default for one that is not. Two that are
        /// worn the same are equal.</summary>
        public static MarkingLineLook WearOf(int style, MarkingLineLook look)
        {
            var wear = new MarkingLineLook();
            LineEnds.CopyWear(ForStyle(style, look), ref wear);
            return wear;
        }

        /// <summary>All values a line of this style is drawn with.</summary>
        public static MarkingLineLook Complete(int style, MarkingLineLook look)
        {
            var result = DefaultsOf(style);
            look = ForStyle(style, look);
            for (int i = 0; i < MarkingLineLook.kSettings; i++)
                if (look.Has((LineSetting)i)) result.Set((LineSetting)i, look.Get((LineSetting)i));
            if (result.Has(LineSetting.SecondColour) && result.Get(LineSetting.SecondColour) == 0)
                result.Set(LineSetting.SecondColour, result.Get(LineSetting.Colour));
            return result;
        }

        /// <summary>Copies of a hand-drawn line on top of each other (MarkingStyleExtensions.DrawPasses).
        /// Paint one can see through is drawn once, or it would not be that.</summary>
        public static int DrawPasses(int style, MarkingLineLook look)
        {
            bool seeThrough = look.Get(LineSetting.Texture) > 0
                || (look.Has(LineSetting.Colour) && (look.Get(LineSetting.Colour) & 0xFF) != 0xFF);
            return seeThrough ? 1 : ((MarkingStyle)style).DrawPasses();
        }

        // ---- Text ----

        // Words of a look in a file and on its way to the panel, by LineSetting value. Never to be
        // changed: files have them. Mirrored in the UI's hooks/useLineLooks.ts.
        private static readonly string[] kWords =
        {
            "colour", "colour2", "width", "dash", "dash2", "gap", "spacing", "align", "swap", "solidmid",
            "tooth", "toothheight", "toothgap", "toothangle", "step", "reach", "right", "outside", "height",
            "texture", "cracks", "cracksize", "voids", "voidsize",
            "every", "startgap", "endgap", "shift", "shiftto", "shiftorder", "turn", "turnto", "turnorder", "follow",
            "lean", "leanto", "leanorder", "pitch", "pitchto", "pitchorder", "pitchline", "raise", "raiseto", "raiseorder",
            "size", "sizeto", "sizeorder", "chance", "spread", "ends", "least", "most", "paint",
            "decalwidth", "decallength", "decalheight", "netwidth", "repeat", "flip",
            "tilesacross", "tilesalong",
        };

        // Which object it is, next to the settings; and the end of a range that has none.
        private const string kModelWord = "model";
        private const string kSameWord = "same";

        /// <summary>The most objects one line can have.</summary>
        public const int kMostObjects = 1000;

        // Smallest and largest value by LineSetting value; colours have none.
        private static readonly (int min, int max)[] kLimits =
        {
            (0, 0), (0, 0), (50, 10000), (100, 30000), (100, 30000), (100, 30000), (100, 10000), (0, 2), (0, 1), (0, 1),
            (300, 10000), (300, 10000), (100, 30000), (-60, 60), (300, 30000), (100, 10000), (0, 1), (0, 1), (0, 1000),
            (0, 100), (0, 100), (10, 1000), (0, 100), (10, 1000),
            (0, 30000), (0, 30000), (0, 30000), (-10000, 10000), (-10000, 10000), (0, 1), (-360, 360), (-360, 360), (0, 1), (0, 1),
            (-90, 90), (-90, 90), (0, 1), (-90, 90), (-90, 90), (0, 1), (0, 1), (-10000, 10000), (-10000, 10000), (0, 1),
            (1, 500), (1, 500), (0, 1), (0, 100), (0, 3), (0, 2), (0, kMostObjects), (0, kMostObjects), (-1, 255),
            (0, 10000), (0, 10000), (0, 10000), (1, 1000), (100, 10000), (0, 1),
            (10, 2000), (10, 2000),
        };

        // The smallest step from one object to the next and the smallest size of a decal, in
        // centimetres; 0 stands for its own.
        private const int kLeastLength = 10;

        private static bool IsColour(LineSetting setting) => setting <= LineSetting.SecondColour;

        private static bool IsLength(LineSetting setting)
            => !IsColour(setting) && setting != LineSetting.Alignment && setting != LineSetting.Invert && setting != LineSetting.SolidInCentre
               && setting != LineSetting.ToothAngle && setting != LineSetting.RightSide && setting != LineSetting.FromOutside
               && setting < LineSetting.Texture;

        private static bool IsObjectLength(LineSetting setting)
            => (setting >= LineSetting.Every && setting <= LineSetting.ShiftTo) || setting == LineSetting.Raise || setting == LineSetting.RaiseTo
               || (setting >= LineSetting.DecalWidth && setting <= LineSetting.DecalHeight) || setting == LineSetting.Repeat
               // No length, but written the same way.
               || setting == LineSetting.DecalTilesAcross || setting == LineSetting.DecalTilesAlong;

        private static bool CanBeOwn(LineSetting setting)
            => setting == LineSetting.Every || (setting >= LineSetting.DecalWidth && setting <= LineSetting.DecalHeight);

        private static bool IsEndOfRange(LineSetting setting)
            => setting == LineSetting.ShiftTo || setting == LineSetting.TurnTo || setting == LineSetting.LeanTo || setting == LineSetting.PitchTo
               || setting == LineSetting.RaiseTo || setting == LineSetting.SizeTo;

        /// <summary>The name of an object in a text: its type and its name, without the signs the text
        /// itself is made of.</summary>
        public static string ModelText(string type, string name) => Uri.EscapeDataString(type) + "/" + Uri.EscapeDataString(name);

        /// <summary>A look as one word: word=value for every setting with a value, semicolons
        /// between them. Colours as RRGGBB, or RRGGBBAA for paint one can see through, lengths in
        /// metres. Empty for the default look.</summary>
        public static string ToText(MarkingLineLook look)
        {
            if (look.IsDefault) return "";
            var text = new StringBuilder();
            for (int i = 0; i < MarkingLineLook.kSettings; i++)
            {
                var setting = (LineSetting)i;
                if (!look.Has(setting)) continue;
                if (text.Length > 0) text.Append(';');
                int value = look.Get(setting);
                text.Append(kWords[i]).Append('=');
                if (IsColour(setting)) text.Append((value & 0xFF) == 0xFF ? (((uint)value) >> 8).ToString("X6") : ((uint)value).ToString("X8"));
                else if (IsLength(setting)) text.Append((value / 1000m).ToString("0.###", CultureInfo.InvariantCulture));
                else if (value == MarkingLineLook.kSame) text.Append(kSameWord);
                else if (IsObjectLength(setting)) text.Append((value / 100m).ToString("0.##", CultureInfo.InvariantCulture));
                else text.Append(value.ToString(CultureInfo.InvariantCulture));
            }
            if (look.HasModel)
            {
                if (text.Length > 0) text.Append(';');
                text.Append(kModelWord).Append('=').Append(ModelText(look.modelType.ToString(), look.modelName.ToString()));
            }
            return text.ToString();
        }

        /// <summary>Reads what <see cref="ToText"/> writes, within the limits. A word this version does
        /// not know is left out. Throws FormatException for anything else.</summary>
        public static MarkingLineLook Parse(string text)
        {
            var look = new MarkingLineLook();
            if (string.IsNullOrEmpty(text)) return look;
            foreach (string part in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int equals = part.IndexOf('=');
                if (equals <= 0) throw new FormatException($"'{part}' is not a setting of a line's look");
                string word = part.Substring(0, equals).ToLowerInvariant();
                if (word == kModelWord)
                {
                    ReadModel(ref look, part.Substring(equals + 1));
                    continue;
                }
                int index = Array.IndexOf(kWords, word);
                if (index < 0) continue;
                look.Set((LineSetting)index, ParseValue((LineSetting)index, part.Substring(equals + 1)));
            }
            return look;
        }

        private static void ReadModel(ref MarkingLineLook look, string text)
        {
            int slash = text.IndexOf('/');
            if (slash < 0 || slash == text.Length - 1) throw new FormatException($"'{text}' is not the name of an object");
            look.modelType.CopyFromTruncated(Uri.UnescapeDataString(text.Substring(0, slash)));
            look.modelName.CopyFromTruncated(Uri.UnescapeDataString(text.Substring(slash + 1)));
        }

        /// <summary>False, with the default look, for a text that is not one.</summary>
        public static bool TryParse(string text, out MarkingLineLook look)
        {
            try
            {
                look = Parse(text);
                return true;
            }
            catch (FormatException)
            {
                look = default;
                return false;
            }
        }

        private static int ParseValue(LineSetting setting, string text)
        {
            if (IsColour(setting))
            {
                // The second colour can be "the same", which is 0.
                if (setting == LineSetting.SecondColour && text == "0") return 0;
                if ((text.Length != 6 && text.Length != 8) || !uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint colour))
                    throw new FormatException($"'{text}' is not a colour (RRGGBB)");
                return unchecked((int)(text.Length == 6 ? (colour << 8) | 0xFF : colour));
            }
            if (text == kSameWord && IsEndOfRange(setting)) return MarkingLineLook.kSame;
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) || float.IsNaN(number) || float.IsInfinity(number))
                throw new FormatException($"'{text}' is not a number");
            var (min, max) = kLimits[(int)setting];
            if (CanBeOwn(setting) && number != 0f) min = kLeastLength;
            return (int)math.round(math.clamp(IsLength(setting) ? number * 1000f : IsObjectLength(setting) ? number * 100f : number, min, max));
        }
    }

    /// <summary>
    /// The two strokes across at the ends of a zigzag line that begins and ends at its outer side, from
    /// the drawn line to that side. They cannot be in the repeated picture of the pattern, so they are
    /// lines of their own. Called from Burst jobs too: no lookups in managed tables here.
    /// </summary>
    public static class LineEnds
    {
        public const int kZigZagWidthMm = 150;
        public const int kZigZagReachMm = 1000;

        public static bool Has(int style, MarkingLineLook look) => style == (int)MarkingStyle.ZigZag && look.Get(LineSetting.FromOutside) != 0;

        public static void Get(Bezier4x3 line, MarkingLineLook look, out Bezier4x3 atStart, out Bezier4x3 atEnd)
        {
            float reach = (look.Has(LineSetting.Reach) ? look.Get(LineSetting.Reach) : kZigZagReachMm) * 0.001f;
            if (look.Get(LineSetting.RightSide) == 0) reach = -reach;
            float2 start = MathUtils.Right(math.normalizesafe(MathUtils.StartTangent(line).xz)) * reach;
            float2 end = MathUtils.Right(math.normalizesafe(MathUtils.EndTangent(line).xz)) * reach;
            atStart = NetUtils.StraightCurve(line.a, line.a + new float3(start.x, 0f, start.y));
            atEnd = NetUtils.StraightCurve(line.d, line.d + new float3(end.x, 0f, end.y));
        }

        /// <summary>The look of a stroke, for a line of the style Solid: the zigzag's colour, or that
        /// of the style where it has none, its width and its wear.</summary>
        public static MarkingLineLook LookOf(MarkingLineLook look)
        {
            var stroke = new MarkingLineLook();
            if (look.Has(LineSetting.Colour)) stroke.Set(LineSetting.Colour, look.Get(LineSetting.Colour));
            CopyWear(look, ref stroke);
            stroke.Set(LineSetting.Width, look.Has(LineSetting.Width) ? look.Get(LineSetting.Width) : kZigZagWidthMm);
            return stroke;
        }

        public static void CopyWear(MarkingLineLook from, ref MarkingLineLook to)
        {
            for (var wear = LineSetting.Texture; wear <= LineSetting.VoidsScale; wear++)
                if (from.Has(wear)) to.Set(wear, from.Get(wear));
        }
    }
}
