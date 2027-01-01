using System.IO;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;
using Random = Unity.Mathematics.Random;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// Draws one tile of a line pattern: what tools/make-line-pictures.py does for the looks that ship
    /// with the mod, for looks that are only known in the game (a colour, a width, the lengths of a
    /// dashed line). Everything in metres; x to the right across the line, 0 in its middle, z along it.
    /// Repeated along the line the tiles fit each other.
    /// </summary>
    internal sealed class LinePicture
    {
        // The game reads a tile shorter than this as one of this length (BatchDataHelpers.BuildCurveMatrix).
        private const float kShortestTileM = 1f;
        // Worn paint: long enough that the eye does not see the wear come back.
        private const float kShortestWornTileM = 8f;
        // Rows a row of pixels is worked out in.
        private const int kSubRows = 4;

        /// <summary>Size of the tile in metres: across the line, along it.</summary>
        public readonly float2 size;
        /// <summary>How often the pattern is in the tile, for the game to fit a whole number of
        /// patterns to a line, as with its own dashed lines. A line under half a pattern then gets no
        /// paint. So 0, any length of the picture, for a pattern with an unbroken line in it: its last
        /// dash may be cut.</summary>
        public readonly int patterns;

        private readonly int _columns;
        private readonly int _rows;
        // Red, green, blue and alpha of each pixel, from the lower left corner.
        private readonly byte[] _pixels;
        // How much of a pixel is painted in the first and in the second colour.
        private readonly float[] _first;
        private readonly float[] _second;

        /// <summary>Draws the pattern of a line look that has all its values
        /// (<see cref="LineLooks.Complete"/>).</summary>
        public LinePicture(LinePattern pattern, MarkingLineLook look)
        {
            float width = Metres(look, LineSetting.Width);
            if (pattern == LinePattern.Curb)
            {
                size = new float2(width + 2f * kCurbSurroundM, kCurbTileM);
                _columns = 256;
                _rows = 512;
                _pixels = new byte[_columns * _rows * 4];
                DrawCurb(width, look.Get(LineSetting.Colour));
                return;
            }
            if (pattern == LinePattern.Pavement)
            {
                size = kPavementTileM;
                _columns = _rows = 256;
                _pixels = new byte[_columns * _rows * 4];
                DrawPavement(look.Get(LineSetting.Colour));
                return;
            }

            // Where the lines of a double line are. Of a single one: in the middle.
            float spacing = Metres(look, LineSetting.Spacing);
            int alignment = look.Get(LineSetting.Alignment);
            float left = alignment == 1 ? -spacing : alignment == 2 ? 0f : -0.5f * spacing;
            float right = left + spacing;
            if (look.Get(LineSetting.SolidInCentre) != 0)
            {
                left = 0f;
                right = spacing;
            }
            if (look.Get(LineSetting.Invert) != 0)
            {
                left = -left;
                right = -right;
            }

            float dash = Metres(look, LineSetting.Dash);
            float secondDash = Metres(look, LineSetting.SecondDash);
            float gap = Metres(look, LineSetting.Gap);
            float toothHeight = Metres(look, LineSetting.ToothHeight);
            float toothBase = Metres(look, LineSetting.ToothBase);
            float angle = math.radians(look.Get(LineSetting.ToothAngle));
            float step = Metres(look, LineSetting.Step);
            float reach = Metres(look, LineSetting.Reach) * (look.Get(LineSetting.RightSide) != 0 ? 1f : -1f);

            bool worn = PaintWear.IsWorn(look);
            float shortestTile = worn ? kShortestWornTileM : kShortestTileM;
            float period = shortestTile;
            float half = 0.5f * width;
            switch (pattern)
            {
                case LinePattern.Dashed:
                    period = dash + gap;
                    break;
                case LinePattern.DoubleSolid:
                    half += math.max(math.abs(left), math.abs(right));
                    break;
                case LinePattern.SolidDashed:
                case LinePattern.DoubleDashed:
                    half += math.max(math.abs(left), math.abs(right));
                    period = dash + gap;
                    break;
                case LinePattern.UnevenDashed:
                    half += math.max(math.abs(left), math.abs(right));
                    period = math.max(dash, secondDash) + gap;
                    break;
                case LinePattern.SharkTeeth:
                    // Turned teeth take more room both ways.
                    half = 0.5f * (toothHeight * math.cos(angle) + toothBase * math.abs(math.sin(angle)));
                    period = (toothBase + Metres(look, LineSetting.ToothGap)) / math.cos(angle);
                    break;
                case LinePattern.ZigZag:
                    half += math.abs(reach);
                    period = step;
                    break;
            }
            bool changes = pattern != LinePattern.Solid && pattern != LinePattern.DoubleSolid;
            int count = math.max(1, (int)math.ceil(shortestTile / period - 0.001f));
            patterns = changes && pattern != LinePattern.SolidDashed ? count : 0;
            // Road beside the paint, so that it does not run into the next tile's from afar.
            size = new float2(2f * (half + math.clamp(half, 0.1f, 0.3f)), period * count);
            _columns = size.x <= 2f ? 256 : size.x <= 6f ? 512 : 1024;
            _rows = !changes && !worn ? 64 : size.y <= 2f ? 256 : size.y <= 8f ? 512 : 1024;
            _pixels = new byte[_columns * _rows * 4];
            _first = new float[_columns * _rows];
            _second = new float[_columns * _rows];

            for (int i = 0; i < count; i++)
            {
                float middle = (i + 0.5f) * period;
                switch (pattern)
                {
                    case LinePattern.Solid:
                        AddBar(_first, 0f, width, middle, period);
                        break;
                    case LinePattern.Dashed:
                        AddBar(_first, 0f, width, middle, dash);
                        break;
                    case LinePattern.DoubleSolid:
                        AddBar(_first, left, width, middle, period);
                        AddBar(_second, right, width, middle, period);
                        break;
                    case LinePattern.SolidDashed:
                        AddBar(_first, left, width, middle, period);
                        AddBar(_second, right, width, middle, dash);
                        break;
                    case LinePattern.DoubleDashed:
                        AddBar(_first, left, width, middle, dash);
                        AddBar(_second, right, width, middle, dash);
                        break;
                    case LinePattern.UnevenDashed:
                        AddBar(_first, left, width, middle, dash);
                        AddBar(_second, right, width, middle, secondDash);
                        break;
                    case LinePattern.SharkTeeth:
                        AddTooth(middle, toothBase, toothHeight, angle, look.Get(LineSetting.Invert) != 0);
                        break;
                    case LinePattern.ZigZag:
                        bool outside = look.Get(LineSetting.FromOutside) != 0;
                        var from = new float2(outside ? reach : 0f, middle - 0.5f * period);
                        var turn = new float2(outside ? 0f : reach, middle);
                        AddStroke(from, turn, width);
                        AddStroke(turn, new float2(from.x, middle + 0.5f * period), width);
                        break;
                }
            }
            int second = look.Has(LineSetting.SecondColour) ? look.Get(LineSetting.SecondColour) : look.Get(LineSetting.Colour);
            if (worn) Wear(new PaintWear(look, size.y));
            Colour(look.Get(LineSetting.Colour), second, firstIsRight: left > right, 0.5f * (left + right));
        }

        /// <summary>A picture that is one value all over, for a mesh's metal, coat and shine.</summary>
        public LinePicture(byte red, byte green, byte blue, byte alpha)
        {
            size = 1f;
            _columns = _rows = 4;
            _pixels = new byte[_columns * _rows * 4];
            for (int i = 0; i < _columns * _rows; i++) Put(i, red, green, blue, alpha);
        }

        public void Save(string path)
            => File.WriteAllBytes(path, ImageConversion.EncodeArrayToPNG(_pixels, GraphicsFormat.R8G8B8A8_SRGB, (uint)_columns, (uint)_rows));

        private static float Metres(MarkingLineLook look, LineSetting setting) => look.Get(setting) * 0.001f;

        // ---- Shapes ----

        /// <summary>A stretch of a line along the way.</summary>
        private void AddBar(float[] layer, float x, float width, float z, float length)
        {
            float2 half = 0.5f * new float2(width, length);
            var middle = new float2(x, z);
            Fill(layer, middle - half, middle + new float2(-half.x, half.y), middle + half, middle + new float2(half.x, -half.y));
        }

        private void AddStroke(float2 a, float2 b, float width)
        {
            float2 way = math.normalizesafe(b - a) * (0.5f * width);
            var side = new float2(way.y, -way.x);
            // A little longer than from corner to corner, so that two strokes meet without a notch.
            Fill(_first, a - way - side, b + way - side, b + way + side, a - way + side);
        }

        /// <summary>As the game's give way line: its base along the line, its tip to the left, or with
        /// <paramref name="inverted"/> to the right.</summary>
        private void AddTooth(float z, float baseLength, float height, float angle, bool inverted)
        {
            float tip = inverted ? 0.5f * height : -0.5f * height;
            var middle = new float2(0f, z);
            math.sincos(angle, out float sin, out float cos);
            float2 Turned(float2 p) => middle + new float2(p.x * cos + p.y * sin, p.y * cos - p.x * sin);
            Fill(_first, Turned(new float2(-tip, -0.5f * baseLength)), Turned(new float2(-tip, 0.5f * baseLength)), Turned(new float2(tip, 0f)));
        }

        /// <summary>Paints a convex shape. What reaches over the end of the tile comes in again at its
        /// other end.</summary>
        private void Fill(float[] layer, params float2[] corners)
        {
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < corners.Length; i++)
            {
                low = math.min(low, corners[i].y);
                high = math.max(high, corners[i].y);
            }
            float subRow = size.y / (_rows * kSubRows);
            int from = (int)math.ceil(low / subRow - 0.5f), to = (int)math.floor(high / subRow - 0.5f);
            int subRows = _rows * kSubRows;
            for (int i = from; i <= to; i++)
            {
                float z = (i + 0.5f) * subRow;
                float start = float.MaxValue, end = float.MinValue;
                for (int c = 0; c < corners.Length; c++)
                {
                    float2 a = corners[c], b = corners[(c + 1) % corners.Length];
                    if (a.y <= z == b.y <= z) continue;
                    float x = math.lerp(a.x, b.x, (z - a.y) / (b.y - a.y));
                    start = math.min(start, x);
                    end = math.max(end, x);
                }
                if (start < end) AddSpan(layer, ((i % subRows + subRows) % subRows) / kSubRows, start, end);
            }
        }

        private void AddSpan(float[] layer, int row, float start, float end)
        {
            float scale = _columns / size.x;
            start = math.clamp(start * scale + 0.5f * _columns, 0f, _columns);
            end = math.clamp(end * scale + 0.5f * _columns, 0f, _columns);
            for (int column = (int)start; column < _columns && column < end; column++)
                layer[row * _columns + column] += (math.min(end, column + 1f) - math.max(start, column)) / kSubRows;
        }

        /// <summary>Takes away the paint that is worn off.</summary>
        private void Wear(PaintWear wear)
        {
            float2 pixel = size / new float2(_columns, _rows);
            for (int i = 0; i < _first.Length; i++)
            {
                if (_first[i] <= 0f && _second[i] <= 0f) continue;
                float left = wear.PaintLeft(new float2(i % _columns + 0.5f - 0.5f * _columns, i / _columns + 0.5f) * pixel, math.cmax(pixel));
                _first[i] = math.min(1f, _first[i]) * left;
                _second[i] = math.min(1f, _second[i]) * left;
            }
        }

        // ---- Colours ----

        private void Put(int pixel, float red, float green, float blue, float alpha)
        {
            _pixels[pixel * 4] = (byte)math.clamp(math.round(red), 0f, 255f);
            _pixels[pixel * 4 + 1] = (byte)math.clamp(math.round(green), 0f, 255f);
            _pixels[pixel * 4 + 2] = (byte)math.clamp(math.round(blue), 0f, 255f);
            _pixels[pixel * 4 + 3] = (byte)math.clamp(math.round(alpha), 0f, 255f);
        }

        /// <summary>Red, green, blue and alpha, 0 to 255, of a saved colour (0xRRGGBBAA).</summary>
        private static float4 Channels(int colour)
        {
            uint value = (uint)colour;
            return new float4(value >> 24, (value >> 16) & 0xFF, (value >> 8) & 0xFF, value & 0xFF);
        }

        /// <summary>The colour is also under the see-through part, each on its own side of
        /// <paramref name="border"/>, so no dark fringe appears where the picture is scaled
        /// down.</summary>
        private void Colour(int first, int second, bool firstIsRight, float border)
        {
            float4 one = Channels(first), other = Channels(second);
            float borderColumn = border * _columns / size.x + 0.5f * _columns;
            for (int i = 0; i < _first.Length; i++)
            {
                float a = math.min(1f, _first[i]), b = math.min(1f, _second[i]);
                bool useSecond = a != b ? b > a : (i % _columns + 0.5f > borderColumn) != firstIsRight;
                float4 colour = useSecond ? other : one;
                Put(i, colour.x, colour.y, colour.z, math.max(a * one.w, b * other.w));
            }
        }

        // As tools/make-line-pictures.py draws the curb: three stones in a tile with thin joints, their
        // edges a little lighter, and a dark, fading rim.
        private const float kCurbTileM = 3.182448f;
        private const float kCurbSurroundM = 0.21f;
        private const float kCurbRimM = 0.03f;
        private const float kCurbEdgeM = 0.015f;
        private const float kCurbJointM = 0.012f;

        private void DrawCurb(float width, int colour)
        {
            float4 stone = Channels(colour);
            for (int i = 0; i < _columns * _rows; i++)
            {
                float outside = math.abs(((i % _columns + 0.5f) / _columns - 0.5f) * size.x) - 0.5f * width;
                float along = (i / _columns + 0.5f) / _rows * size.y % (kCurbTileM / 3f);
                if (outside >= 0f)
                    Put(i, 0f, 0f, 0f, outside < kCurbRimM ? math.lerp(190f, 0f, outside / kCurbRimM) * stone.w / 255f : 0f);
                else
                {
                    float shade = along < kCurbJointM ? 0.85f : outside > -kCurbEdgeM ? 1.05f : 1f;
                    Put(i, stone.x * shade, stone.y * shade, stone.z * shade, stone.w);
                }
            }
        }

        /// <summary>The tile of a pavement's picture, both ways.</summary>
        public const float kPavementTileM = 2f;

        /// <summary>Fine grain; it has no pattern, so its edges need not fit each other.</summary>
        private void DrawPavement(int colour)
        {
            float4 concrete = Channels(colour);
            var random = new Random(1);
            for (int i = 0; i < _columns * _rows; i++)
            {
                float shade = random.NextFloat(0.95f, 1.05f);
                Put(i, concrete.x * shade, concrete.y * shade, concrete.z * shade, 255f);
            }
        }
    }
}
