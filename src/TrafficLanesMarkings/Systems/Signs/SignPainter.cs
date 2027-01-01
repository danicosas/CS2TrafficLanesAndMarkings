using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace TrafficLanesMarkings.Systems.Signs
{
    /// <summary>
    /// Where the boards of a sign are in its picture: one above the other, in points from the lower
    /// left corner.
    /// </summary>
    internal readonly struct SignSheet
    {
        // Points a metre. A letter on a highway sign is then about 23 points high, one on a street
        // name's plate about 26.
        private const float kPointsPerMetre = 64f;
        private const float kPointsPerMetrePlate = 256f;
        // Wider boards than this get fewer points a metre.
        private const float kMaxPoints = 1024f;
        // Between two boards, so that one does not show in the smaller copies of the other.
        private const int kGap = 4;
        // The picture is packed in blocks of four by four points.
        private const int kBlock = 4;

        private readonly List<SignBoard> _boards;
        public readonly float pointsPerMetre;
        public readonly int2 size;

        public SignSheet(List<SignBoard> boards)
        {
            _boards = boards;
            float width = 0f;
            bool plates = true;
            for (int i = 0; i < boards.Count; i++)
            {
                width = math.max(width, boards[i].size.x);
                plates &= boards[i].twoSided;
            }
            pointsPerMetre = math.min(plates ? kPointsPerMetrePlate : kPointsPerMetre, kMaxPoints / math.max(width, 0.1f));
            int height = 0;
            for (int i = 0; i < boards.Count; i++) height += RowsOf(boards[i], pointsPerMetre) + kGap;
            size = new int2(RoundUp((int)math.ceil(width * pointsPerMetre)), RoundUp(height));
        }

        private static int RowsOf(SignBoard board, float pointsPerMetre) => (int)math.ceil(board.size.y * pointsPerMetre);

        private static int RoundUp(int points) => math.max(kBlock, (points + kBlock - 1) / kBlock * kBlock);

        /// <summary>The lower left corner of a board.</summary>
        public int2 CornerOf(int board)
        {
            int row = 0;
            for (int i = 0; i < board; i++) row += RowsOf(_boards[i], pointsPerMetre) + kGap;
            return new int2(0, row);
        }

        /// <summary>Left, bottom, right, top of a board, as parts of the picture.</summary>
        public float4 UvOf(int board)
        {
            float2 corner = CornerOf(board);
            return new float4(corner / size, (corner + _boards[board].size * pointsPerMetre) / size);
        }
    }

    /// <summary>
    /// Paints the boards of a sign into one picture: the shapes of <see cref="SignBoard.shapes"/> and
    /// the letters of <see cref="SignBoard.texts"/> over them, with smooth edges. Two Burst jobs, run
    /// at once; a sign over a highway has about 300,000 points. Main thread only.
    /// </summary>
    internal sealed class SignPainter
    {
        // Letters are a little bolder than the font, as on road signs: this much past their edge
        // still counts, where half is the edge itself.
        private const float kEdge = 0.44f;
        // Points; less than the gap between two boards.
        private const float kOverEdge = 2f;

        private struct Letter
        {
            /// <summary>Left, bottom, right, top, in points.</summary>
            public float4 place;
            public float4 uv;
            public Color32 color;
        }

        private readonly SignLetters _letters;

        public SignPainter(SignLetters letters) => _letters = letters;

        public Texture2D Paint(List<SignBoard> boards)
        {
            var sheet = new SignSheet(boards);
            var points = new NativeArray<Color32>(sheet.size.x * sheet.size.y, Allocator.TempJob);
            var shapes = new NativeList<SignShape>(Allocator.TempJob);
            var letters = new NativeList<Letter>(Allocator.TempJob);
            try
            {
                for (int i = 0; i < boards.Count; i++) CollectShapes(boards[i], sheet, i, shapes);
                new PaintShapesJob { m_Shapes = shapes.AsArray(), m_Size = sheet.size, m_Points = points }.Run();
                // Laying the texts out can add pictures, so that comes first.
                for (int i = 0; i < boards.Count; i++)
                    for (int t = 0; t < boards[i].texts.Count; t++) _letters.Get(boards[i].texts[t].text);
                for (int picture = 0; picture < _letters.Pictures.Count; picture++)
                {
                    letters.Clear();
                    for (int i = 0; i < boards.Count; i++) CollectLetters(boards[i], sheet, i, picture, letters);
                    if (letters.Length == 0) continue;
                    LetterPicture source = _letters.Pictures[picture];
                    // The font's picture is gone.
                    if (source.texture == null) continue;
                    new PaintLettersJob
                    {
                        m_Letters = letters.AsArray(),
                        m_Picture = source.texture.GetRawTextureData<byte>(),
                        m_PictureSize = new int2(source.texture.width, source.texture.height),
                        m_Spread = source.spread,
                        m_Size = sheet.size,
                        m_Points = points,
                    }.Run();
                }

                var texture = new Texture2D(sheet.size.x, sheet.size.y, TextureFormat.RGBA32, mipChain: true)
                {
                    name = "TrafficLanesMarkings Sign",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 8,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                texture.SetPixelData(points, 0);
                texture.Apply(updateMipmaps: true, makeNoLongerReadable: false);
                texture.Compress(highQuality: false);
                texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                return texture;
            }
            finally
            {
                points.Dispose();
                shapes.Dispose();
                letters.Dispose();
            }
        }

        private static void CollectShapes(SignBoard board, in SignSheet sheet, int index, NativeList<SignShape> shapes)
        {
            float2 corner = sheet.CornerOf(index);
            for (int i = 0; i < board.shapes.Count; i++)
            {
                SignShape shape = board.shapes[i];
                shape.centre = corner + shape.centre * sheet.pointsPerMetre;
                shape.half *= sheet.pointsPerMetre;
                shape.radius *= sheet.pointsPerMetre;
                // The first is the ground of the board: a little over its edge, into the gap.
                if (i == 0) shape.half += kOverEdge;
                shapes.Add(shape);
            }
        }

        private void CollectLetters(SignBoard board, in SignSheet sheet, int index, int picture, NativeList<Letter> letters)
        {
            float2 corner = sheet.CornerOf(index);
            for (int i = 0; i < board.texts.Count; i++)
            {
                SignText text = board.texts[i];
                SignWord word = _letters.Get(text.text);
                float2 at = corner + text.at * sheet.pointsPerMetre;
                float scale = text.capHeight * sheet.pointsPerMetre;
                for (int k = 0; k < word.letters.Count; k++)
                {
                    SignLetter letter = word.letters[k];
                    if (letter.picture != picture) continue;
                    letters.Add(new Letter { place = at.xyxy + letter.place * scale, uv = letter.uv, color = text.color });
                }
            }
        }

        /// <summary>Lays a colour over a point; <paramref name="cover"/> is 0 to 1.</summary>
        private static Color32 Over(Color32 below, Color32 color, float cover)
        {
            int part = (int)math.round(cover * 256f);
            return new Color32(
                (byte)(below.r + (((color.r - below.r) * part) >> 8)),
                (byte)(below.g + (((color.g - below.g) * part) >> 8)),
                (byte)(below.b + (((color.b - below.b) * part) >> 8)),
                255);
        }

        [BurstCompile]
        private struct PaintShapesJob : IJob
        {
            [ReadOnly] public NativeArray<SignShape> m_Shapes;
            public int2 m_Size;
            public NativeArray<Color32> m_Points;

            public void Execute()
            {
                // What shows between the boards in the smaller copies.
                Color32 ground = m_Shapes.Length > 0 ? m_Shapes[0].color : default;
                ground.a = 255;
                for (int i = 0; i < m_Points.Length; i++) m_Points[i] = ground;
                for (int i = 0; i < m_Shapes.Length; i++) Paint(m_Shapes[i]);
            }

            private void Paint(in SignShape shape)
            {
                float reach = shape.kind == SignShapeKind.Arrow ? math.length(shape.half) : 0f;
                float2 half = math.max(shape.half, reach);
                int2 from = math.clamp((int2)math.floor(shape.centre - half - 1f), 0, m_Size);
                int2 to = math.clamp((int2)math.ceil(shape.centre + half + 1f), 0, m_Size);
                math.sincos(shape.angle, out float sin, out float cos);
                for (int y = from.y; y < to.y; y++)
                {
                    for (int x = from.x; x < to.x; x++)
                    {
                        float2 point = new float2(x + 0.5f, y + 0.5f) - shape.centre;
                        float outside = shape.kind == SignShapeKind.Box
                            ? OutsideBox(point, shape.half, shape.radius)
                            : OutsideArrow(new float2(point.x * cos - point.y * sin, point.x * sin + point.y * cos), shape.half);
                        float cover = math.saturate(0.5f - outside);
                        if (cover <= 0f) continue;
                        int index = y * m_Size.x + x;
                        m_Points[index] = Over(m_Points[index], shape.color, cover);
                    }
                }
            }

            /// <summary>Points from the edge of a rectangle around 0, less than 0 inside.</summary>
            private static float OutsideBox(float2 point, float2 half, float radius)
            {
                float2 beyond = math.abs(point) - half + radius;
                return math.length(math.max(beyond, 0f)) + math.min(math.cmax(beyond), 0f) - radius;
            }

            /// <summary>The same for an arrow that points up: a shaft, and a head as wide as the arrow
            /// that takes up the upper part.</summary>
            private static float OutsideArrow(float2 point, float2 half)
            {
                const float kHead = 0.75f;
                const float kShaft = 0.3f;
                // How far the shaft goes on into the head, so that no seam shows.
                const float kInto = 0.3f;
                float headHeight = math.min(half.x * 2f * kHead, half.y * 1.6f);
                float foot = half.y - headHeight;
                float top = foot + headHeight * kInto;
                float shaft = OutsideBox(point - new float2(0f, (top - half.y) * 0.5f), new float2(half.x * kShaft, (top + half.y) * 0.5f), 0f);
                // The head's two slanting sides, and its foot.
                float2 side = math.normalize(new float2(headHeight, half.x));
                float slant = math.dot(new float2(math.abs(point.x), point.y - half.y), side);
                return math.min(shaft, math.max(slant, foot - point.y));
            }
        }

        [BurstCompile]
        private struct PaintLettersJob : IJob
        {
            [ReadOnly] public NativeArray<Letter> m_Letters;
            [ReadOnly] public NativeArray<byte> m_Picture;
            public int2 m_PictureSize;
            public float m_Spread;
            public int2 m_Size;
            public NativeArray<Color32> m_Points;

            public void Execute()
            {
                // The picture is not there yet, or not one byte a point after all.
                if (m_Picture.Length < m_PictureSize.x * m_PictureSize.y || math.any(m_PictureSize < 2)) return;
                for (int i = 0; i < m_Letters.Length; i++) Paint(m_Letters[i]);
            }

            private void Paint(in Letter letter)
            {
                float2 size = letter.place.zw - letter.place.xy;
                // Points of the letter's picture to one point here.
                float2 step = (letter.uv.zw - letter.uv.xy) * m_PictureSize / size;
                float sharpness = m_Spread / math.max(step.y, 0.0001f);
                int2 from = math.clamp((int2)math.floor(letter.place.xy), 0, m_Size);
                int2 to = math.clamp((int2)math.ceil(letter.place.zw), 0, m_Size);
                for (int y = from.y; y < to.y; y++)
                {
                    for (int x = from.x; x < to.x; x++)
                    {
                        float2 inside = new float2(x + 0.5f, y + 0.5f) - letter.place.xy;
                        if (math.any(inside < 0f) || math.any(inside > size)) continue;
                        float cover = math.saturate((Read(letter.uv.xy * m_PictureSize + inside * step) - kEdge) * sharpness + 0.5f);
                        if (cover <= 0f) continue;
                        int index = y * m_Size.x + x;
                        m_Points[index] = Over(m_Points[index], letter.color, cover);
                    }
                }
            }

            /// <summary>The picture between its points, 0 to 1.</summary>
            private float Read(float2 at)
            {
                at = math.clamp(at - 0.5f, 0f, (float2)m_PictureSize - 1.001f);
                int2 low = (int2)math.floor(at);
                float2 part = at - low;
                int row = low.y * m_PictureSize.x + low.x;
                float bottom = math.lerp(m_Picture[row], m_Picture[row + 1], part.x);
                float top = math.lerp(m_Picture[row + m_PictureSize.x], m_Picture[row + m_PictureSize.x + 1], part.x);
                return math.lerp(bottom, top, part.y) / 255f;
            }
        }
    }
}
