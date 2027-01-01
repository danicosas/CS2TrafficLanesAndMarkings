using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>One object of a line.</summary>
    public struct LineObjectPlace
    {
        /// <summary>At the height of the line.</summary>
        public float3 position;
        /// <summary>Metres above the surface.</summary>
        public float raise;
        public quaternion rotation;
        /// <summary>Percent of the model's own size.</summary>
        public float size;
    }

    /// <summary>
    /// Where the objects of a line of props, trees or decals stand, and along which curves a network
    /// line runs. The rules are those of the object line styles of the first game's Intersection
    /// Marking Tool: how many objects there are, how far apart, and what is picked by chance.
    /// Turned along the line, the front of a model points where the line goes, as in Advanced Line
    /// Tool.
    /// </summary>
    public static class LineObjectPlaces
    {
        /// <summary>A value that is picked by chance between two, or runs from one to the
        /// other.</summary>
        private struct Span
        {
            public float from;
            public float to;
            public bool inOrder;

            /// <param name="share">How far along the line, 0 to 1.</param>
            public float At(ref Random random, float share)
            {
                // Always drawn, so that a range for one setting does not change what is picked for another.
                float chance = random.NextFloat();
                return math.lerp(from, to, inOrder ? share : chance);
            }
        }

        /// <param name="path">The part of the line that is shown.</param>
        /// <param name="modelLength">Of the object, in metres: from one to the next without a
        /// distance of the player's.</param>
        /// <param name="seed">Another one picks other values by chance.</param>
        public static void Collect(Bezier4x3 path, int style, in MarkingLineLook look, float modelLength, uint seed, List<LineObjectPlace> into)
        {
            Span shift = ReadSpan(style, look, LineSetting.Shift, 0.01f);
            Span turn = ReadSpan(style, look, LineSetting.Turn, 1f);
            Span lean = ReadSpan(style, look, LineSetting.Lean, 1f);
            Span pitch = ReadSpan(style, look, LineSetting.Pitch, 1f);
            Span raise = ReadSpan(style, look, LineSetting.Raise, 0.01f);
            Span size = ReadSpan(style, look, LineSetting.Size, 1f);
            bool follow = LineLooks.Value(style, look, LineSetting.FollowLine) != 0;
            bool pitchOfLine = LineLooks.Value(style, look, LineSetting.PitchOfLine) != 0;
            int chance = LineLooks.Value(style, look, LineSetting.Chance);
            var spread = (ObjectSpread)LineLooks.Value(style, look, LineSetting.Spread);
            var ends = (ObjectEnds)LineLooks.Value(style, look, LineSetting.Ends);
            int least = LineLooks.Value(style, look, LineSetting.LeastCount);
            int most = math.max(least, LineLooks.Value(style, look, LineSetting.MostCount));

            // Measured along the middle of where the objects go.
            float middle = (shift.from + shift.to) * 0.5f;
            path = ToSide(WithDirections(path), middle, middle);
            if (!TryLeaveEnds(ref path, style, look)) return;
            float length = MathUtils.Length(path.xz);
            float step = LineLooks.Value(style, look, LineSetting.Every) * 0.01f;
            if (step <= 0f) step = math.max(0.1f, modelLength * (style == (int)MarkingStyle.Decals ? 1f : size.from * 0.01f));

            int count;
            switch (spread)
            {
                case ObjectSpread.ExactWithEnds: count = math.max((int)math.round(length / step - 1.5f), 0); break;
                case ObjectSpread.Fitted: count = (int)math.round(length / step); break;
                case ObjectSpread.FittedWithEnds: count = math.max((int)math.round(length / step) - 1, 0); break;
                default: count = (int)math.ceil(length / step); break;
            }
            count = math.clamp(count, least, most);
            float first;
            if (spread == ObjectSpread.FittedWithEnds)
            {
                step = length / (count + 1);
                first = step;
            }
            else
            {
                if (spread == ObjectSpread.Fitted && count > 0) step = length / count;
                first = (length - (count - 1) * step) * 0.5f;
            }

            bool withEnds = spread == ObjectSpread.ExactWithEnds || spread == ObjectSpread.FittedWithEnds;
            if (withEnds && ends != ObjectEnds.End) Add(0f, 0);
            for (int i = 0; i < count; i++)
            {
                float distance = first + i * step;
                // More than fit, because the player asked for that many.
                if (distance < -0.01f || distance > length + 0.01f) continue;
                if (RandomFor(seed, i + 1, 1).NextInt(1, 101) > chance) continue;
                Add(distance, i + 1);
            }
            if (withEnds && ends != ObjectEnds.Start) Add(length, count + 1);

            void Add(float distance, int number)
            {
                Random random = RandomFor(seed, number, 0);
                float share = length > 0f ? math.saturate(distance / length) : 0f;
                var t = new Bounds1(0f, 1f);
                if (distance <= 0f) t.max = 0f;
                else if (distance < length) MathUtils.ClampLength(path.xz, ref t, distance);
                float3 tangent = MathUtils.Tangent(path, t.max);
                float2 direction = math.normalizesafe(tangent.xz, new float2(0f, 1f));

                float3 position = MathUtils.Position(path, t.max);
                position.xz += MathUtils.Right(direction) * (shift.At(ref random, share) - middle);
                float turned = turn.At(ref random, share);
                float leaning = lean.At(ref random, share);
                float pitched = pitch.At(ref random, share);
                float raised = raise.At(ref random, share);
                float sized = size.At(ref random, share);

                float heading = math.atan2(direction.x, direction.y);
                float steep = pitchOfLine ? math.atan2(tangent.y, math.length(tangent.xz)) : math.radians(pitched);
                // Leaning is seen from the line, also for an object that does not turn with it.
                quaternion rotation = math.mul(quaternion.RotateY(heading), math.mul(quaternion.RotateX(-steep),
                    math.mul(quaternion.RotateZ(-math.radians(leaning)), quaternion.RotateY(math.radians(turned) - (follow ? 0f : heading)))));
                into.Add(new LineObjectPlace { position = position, raise = raised, rotation = rotation, size = math.round(sized) });
            }
        }

        /// <summary>The pieces of a network line, one after the other, at the height of the line.</summary>
        /// <param name="raise">Metres above the surface, at the beginning and at the end of each
        /// piece.</param>
        public static void CollectNetwork(Bezier4x3 path, in MarkingLineLook look, List<Bezier4x3> into, List<float2> raise)
        {
            const int style = (int)MarkingStyle.Network;
            Span shift = ReadSpan(style, look, LineSetting.Shift, 0.01f);
            Span height = ReadSpan(style, look, LineSetting.Raise, 0.01f);
            path = ToSide(WithDirections(path), shift.from, shift.to);
            if (!TryLeaveEnds(ref path, style, look)) return;
            float2 heights = new float2(height.from, height.to);
            if (LineLooks.Value(style, look, LineSetting.Flip) != 0)
            {
                path = MathUtils.Invert(path);
                heights = heights.yx;
            }
            int count = math.max(1, (int)math.ceil(MathUtils.Length(path) / (LineLooks.Value(style, look, LineSetting.Repeat) * 0.01f) - 0.001f));
            for (int i = 0; i < count; i++)
            {
                var t = new float2(i, i + 1) / count;
                into.Add(count == 1 ? path : MathUtils.Cut(path, t));
                raise.Add(heights.x + (heights.y - heights.x) * t);
            }
        }

        // The end of a range and its order come right after its beginning (LineSetting).
        private static Span ReadSpan(int style, in MarkingLineLook look, LineSetting setting, float unit)
        {
            int from = LineLooks.Value(style, look, setting), to = LineLooks.Value(style, look, setting + 1);
            return new Span
            {
                from = from * unit,
                to = (to == MarkingLineLook.kSame ? from : to) * unit,
                inOrder = LineLooks.Value(style, look, setting + 2) != 0,
            };
        }

        /// <summary>Takes the gaps at its ends off. False when nothing is left.</summary>
        private static bool TryLeaveEnds(ref Bezier4x3 path, int style, in MarkingLineLook look)
        {
            float start = LineLooks.Value(style, look, LineSetting.StartGap) * 0.01f;
            float end = LineLooks.Value(style, look, LineSetting.EndGap) * 0.01f;
            float length = MathUtils.Length(path.xz);
            if (start + end >= length) return false;
            if (start == 0f && end == 0f) return true;
            var toStart = new Bounds1(0f, 1f);
            var toEnd = new Bounds1(0f, 1f);
            if (start > 0f) MathUtils.ClampLength(path.xz, ref toStart, start); else toStart.max = 0f;
            if (end > 0f) MathUtils.ClampLength(path.xz, ref toEnd, length - end);
            path = MathUtils.Cut(path, new float2(toStart.max, toEnd.max));
            return true;
        }

        /// <summary>The line moved to its right, by another distance at its end.</summary>
        private static Bezier4x3 ToSide(Bezier4x3 path, float start, float end)
            => start == 0f && end == 0f ? path : NetUtils.OffsetCurveLeftSmooth(path, new float2(-start, -end));

        /// <summary>A line without a curve has its control points at its ends and so no direction
        /// there.</summary>
        private static Bezier4x3 WithDirections(Bezier4x3 path)
        {
            bool noStart = math.distancesq(path.a.xz, path.b.xz) < 1e-4f, noEnd = math.distancesq(path.c.xz, path.d.xz) < 1e-4f;
            if (noStart && noEnd) return NetUtils.StraightCurve(path.a, path.d);
            if (noStart) path.b = math.lerp(path.a, path.c, 0.1f);
            if (noEnd) path.c = math.lerp(path.d, path.b, 0.1f);
            return path;
        }

        private static Random RandomFor(uint seed, int number, int use)
            => new Random(math.max(1u, math.hash(new uint3(seed, (uint)number, (uint)use))));
    }
}
