using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using Random = Unity.Mathematics.Random;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// The wear of a line's paint, as the first game's Intersection Marking Tool has it: a mottled
    /// texture, cracks and patches without paint. Says for every place of a <see cref="LinePicture"/>
    /// how much of the paint is left. It comes back after the length of the tile, so tiles fit each
    /// other along the line. The same settings always give the same wear.
    /// </summary>
    internal readonly struct PaintWear
    {
        // Sizes in metres at a scale of 100 %.
        private const float kGrainM = 0.03f;
        private const float kCrackedPieceM = 0.45f;
        private const float kCrackM = 0.015f;
        private const float kPatchM = 0.25f;

        // One for each pattern of random numbers.
        private const int kGrainSeed = 1, kBendSeed = 2, kPieceSeed = 3, kCrackedSeed = 4, kPatchSeed = 5, kRaggedSeed = 6;

        private readonly float _tileM;
        private readonly float _texture;
        private readonly float _cracks;
        private readonly float _cracksScale;
        private readonly float _voids;
        private readonly float _voidsScale;

        /// <param name="look">With all its values (LineLooks.Complete).</param>
        /// <param name="tileM">Length of the picture along the line.</param>
        public PaintWear(MarkingLineLook look, float tileM)
        {
            _tileM = tileM;
            _texture = look.Get(LineSetting.Texture) * 0.01f;
            _cracks = look.Get(LineSetting.Cracks) * 0.01f;
            _cracksScale = look.Get(LineSetting.CracksScale) * 0.01f;
            _voids = look.Get(LineSetting.Voids) * 0.01f;
            _voidsScale = look.Get(LineSetting.VoidsScale) * 0.01f;
        }

        public static bool IsWorn(MarkingLineLook look)
            => look.Get(LineSetting.Texture) > 0 || look.Get(LineSetting.Cracks) > 0 || look.Get(LineSetting.Voids) > 0;

        /// <summary>0: none, 1: all of it.</summary>
        /// <param name="place">In metres, across the line and along it.</param>
        /// <param name="pixelM">Size of a pixel, over which edges are softened.</param>
        public float PaintLeft(float2 place, float pixelM)
        {
            float left = 1f;
            if (_texture > 0f) left -= _texture * Lumps(place, kGrainM, kGrainSeed);
            if (_cracks > 0f) left *= 1f - Crack(place, pixelM);
            if (_voids > 0f)
            {
                float lumps = 0.7f * Lumps(place, kPatchM * _voidsScale, kPatchSeed) + 0.3f * Lumps(place, 0.3f * kPatchM * _voidsScale, kRaggedSeed);
                left *= 1f - Below(lumps, _voids);
            }
            return left;
        }

        /// <summary>Cracks run between irregular pieces, the more of them open the higher the
        /// setting.</summary>
        private float Crack(float2 place, float pixelM)
        {
            float pieceM = kCrackedPieceM * _cracksScale;
            float open = Below(Lumps(place, 2f * pieceM, kCrackedSeed), _cracks);
            if (open <= 0f) return 0f;

            // Bent, or the pieces would have straight sides.
            float bend = 0.5f * pieceM * (Lumps(place, 0.35f * pieceM, kBendSeed) - 0.5f);
            place += new float2(bend, bend);

            // On a border between two pieces the middles of both are equally far.
            float2 cell = Cell(pieceM, out int rows);
            var home = (int2)math.floor(place / cell);
            float nearest = float.MaxValue, second = float.MaxValue;
            for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
            {
                int2 at = home + new int2(x, y);
                float away = math.distance(place, (at + RandomAt(at, rows, kPieceSeed).NextFloat2()) * cell);
                if (away < nearest)
                {
                    second = nearest;
                    nearest = away;
                }
                else second = math.min(second, away);
            }
            float widthM = kCrackM * _cracksScale;
            // One thinner than a pixel covers a part of it.
            return open * math.min(1f, widthM / pixelM) * math.saturate((widthM - (second - nearest)) / pixelM + 0.5f);
        }

        /// <summary>1 where the lumps are lower than what gives this share of the area, with a soft
        /// edge.</summary>
        private static float Below(float lumps, float share)
            // Most lumps are of middling height; this spreads them.
            => math.saturate((share * 1.1f - math.smoothstep(0.2f, 0.8f, lumps)) / 0.1f);

        /// <summary>Smooth random lumps of about this size, from 0 to 1.</summary>
        private float Lumps(float2 place, float sizeM, int seed)
        {
            float2 cell = Cell(sizeM, out int rows);
            place /= cell;
            var corner = (int2)math.floor(place);
            float2 t = math.smoothstep(0f, 1f, place - corner);
            float near = math.lerp(RandomAt(corner, rows, seed).NextFloat(), RandomAt(corner + new int2(1, 0), rows, seed).NextFloat(), t.x);
            float far = math.lerp(RandomAt(corner + new int2(0, 1), rows, seed).NextFloat(), RandomAt(corner + new int2(1, 1), rows, seed).NextFloat(), t.x);
            return math.lerp(near, far, t.y);
        }

        /// <summary>A grid with a whole number of rows in the tile.</summary>
        private float2 Cell(float sizeM, out int rows)
        {
            rows = math.max(1, (int)math.round(_tileM / sizeM));
            return new float2(sizeM, _tileM / rows);
        }

        /// <summary>The random numbers of a cell of the grid, the same a tile further on.</summary>
        private static Random RandomAt(int2 cell, int rows, int seed)
            => Random.CreateFromIndex(math.hash(new int3(cell.x, (cell.y % rows + rows) % rows, seed)) >> 1);
    }
}
