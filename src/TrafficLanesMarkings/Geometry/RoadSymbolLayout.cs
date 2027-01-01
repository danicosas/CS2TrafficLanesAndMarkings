using System.Collections.Generic;
using System.Text;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>One picture of a symbol or text on a lane, in metres of the road type.</summary>
    public struct RoadGlyph
    {
        /// <summary>A name of <see cref="Systems.Prefabs.SymbolPictures"/>, without the colour.</summary>
        public string picture;
        /// <summary>From the middle of the lane to the middle of the picture, positive to the
        /// driver's right.</summary>
        public float asideM;
        public float widthM;
    }

    /// <summary>
    /// How symbols and texts are laid out on a lane: which pictures, how wide and how long. All of
    /// it follows the width of the lane. Texts are one row across the lane in letters that are
    /// stretched along it, as on real roads, where a driver sees them at a flat angle; a long one
    /// gets narrower letters, so it always fits. A speed number is such a row of digits.
    /// </summary>
    public static class RoadSymbolLayout
    {
        // Shares of the lane's width. On a lane of 3 m: letters 0.6 m wide and 3.5 m long in a row
        // of at most 2.4 m, arrows 1.6 m by 3.5 m, a bicycle 1.5 m by 2.4 m.
        private const float kRow = 0.8f;
        private const float kLetter = 0.2f;
        private const float kLetterLength = 3.5f / 3f;
        private const float kArrow = 1.6f / 3f;
        private const float kArrowLength = 3.5f / 3f;
        private const float kBicycle = 0.5f;
        private const float kBicycleLength = 0.8f;
        // In widths of a letter.
        private const float kGap = 0.14f;
        private const float kSpace = 0.6f;

        private const string kBusWord = "BUS";

        public static bool HasText(RoadSymbolKind kind) => kind == RoadSymbolKind.Text || kind == RoadSymbolKind.Number;

        /// <summary>What the player typed as it is painted and saved: capitals, digits and single
        /// spaces, at most <see cref="MarkingSymbol.kMaxTextLength"/>; for a speed number digits
        /// only.</summary>
        public static string CleanText(RoadSymbolKind kind, string typed)
        {
            if (!HasText(kind)) return "";
            var text = new StringBuilder();
            foreach (char c in (typed ?? "").ToUpperInvariant())
            {
                bool digit = c >= '0' && c <= '9';
                bool other = kind == RoadSymbolKind.Text && ((c >= 'A' && c <= 'Z') || (c == ' ' && text.Length > 0 && text[text.Length - 1] != ' '));
                if ((digit || other) && text.Length < MarkingSymbol.kMaxTextLength) text.Append(c);
            }
            return text.ToString().TrimEnd(' ');
        }

        /// <summary>Metres along the road, on a lane this wide.</summary>
        public static float LengthM(RoadSymbolKind kind, float laneWidthM)
            => laneWidthM * (kind == RoadSymbolKind.Bicycle ? kBicycleLength : kind <= RoadSymbolKind.Bus ? kLetterLength : kArrowLength);

        /// <summary>Metres across the road, on a lane this wide.</summary>
        public static float WidthM(RoadSymbolKind kind, float laneWidthM)
            => laneWidthM * (kind == RoadSymbolKind.Bicycle ? kBicycle : kind <= RoadSymbolKind.Bus ? kRow : kArrow);

        /// <summary>The pictures of a symbol, for traffic that keeps to the right or, with
        /// <paramref name="leftHandTraffic"/>, to the left.</summary>
        public static void Build(RoadSymbolKind kind, string text, bool leftHandTraffic, float laneWidthM, List<RoadGlyph> into)
        {
            into.Clear();
            switch (kind)
            {
                case RoadSymbolKind.Text:
                case RoadSymbolKind.Number:
                    AddRow(text, laneWidthM, into);
                    break;
                case RoadSymbolKind.Bus:
                    AddRow(kBusWord, laneWidthM, into);
                    break;
                case RoadSymbolKind.Bicycle:
                    into.Add(new RoadGlyph { picture = "Bicycle", widthM = laneWidthM * kBicycle });
                    break;
                case RoadSymbolKind.UTurn:
                    AddArrow(ArrowPicture(ArrowDirection.None, leftHandTraffic ? 1 : -1), laneWidthM, into);
                    break;
                default:
                    AddArrow(ArrowPicture(DirectionsOf(kind), 0), laneWidthM, into);
                    break;
            }
        }

        public static void AddArrow(string picture, float laneWidthM, List<RoadGlyph> into)
            => into.Add(new RoadGlyph { picture = picture, widthM = laneWidthM * kArrow });

        private static ArrowDirection DirectionsOf(RoadSymbolKind kind) => kind switch
        {
            RoadSymbolKind.Left => ArrowDirection.Left,
            RoadSymbolKind.Right => ArrowDirection.Right,
            RoadSymbolKind.StraightLeft => ArrowDirection.Forward | ArrowDirection.Left,
            RoadSymbolKind.StraightRight => ArrowDirection.Forward | ArrowDirection.Right,
            RoadSymbolKind.LeftRight => ArrowDirection.Left | ArrowDirection.Right,
            // Straight, and a kind of a later version.
            _ => ArrowDirection.Forward,
        };

        /// <summary>The picture of an arrow that shows these directions, and with
        /// <paramref name="uTurn"/> -1 or 1 a U-turn to the left or right as well.</summary>
        public static string ArrowPicture(ArrowDirection directions, int uTurn)
            => "Arrow"
                + ((directions & ArrowDirection.Forward) != 0 ? "F" : "")
                + ((directions & ArrowDirection.Left) != 0 ? "L" : "")
                + ((directions & ArrowDirection.Right) != 0 ? "R" : "")
                + (uTurn < 0 ? "UL" : uTurn > 0 ? "UR" : "");

        /// <summary>The picture of the arrow of a lane that merges into the one on its left or
        /// right.</summary>
        public static string MergePicture(bool left) => left ? "ArrowML" : "ArrowMR";

        private static void AddRow(string text, float laneWidthM, List<RoadGlyph> into)
        {
            float row = 0f;
            for (int i = 0; i < text.Length; i++) row += LetterWidth(text[i]) + (i > 0 ? kGap : 0f);
            if (row <= 0f) return;
            float unit = laneWidthM * System.Math.Min(kLetter, kRow / row);
            float at = row * -0.5f;
            for (int i = 0; i < text.Length; i++)
            {
                float width = LetterWidth(text[i]);
                if (text[i] != ' ')
                    into.Add(new RoadGlyph { picture = text[i].ToString(), asideM = (at + width * 0.5f) * unit, widthM = width * unit });
                at += width + kGap;
            }
        }

        // The pictures are drawn for these widths: WIDTHS in tools/make-line-pictures.py.
        private static float LetterWidth(char letter) => letter switch
        {
            ' ' => kSpace,
            'I' => 0.35f,
            '1' => 0.55f,
            'M' or 'W' => 1.25f,
            _ => 1f,
        };
    }
}
