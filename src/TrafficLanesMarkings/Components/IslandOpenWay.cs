using Colossal.Serialization.Entities;
using Game.Pathfind;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// One way through a junction that stays open although a raised island lies on it: the junction or
    /// its roads changed after the island was drawn, and closing it would leave a lane without a way
    /// on, which takes the player's yes. A buffer on the junction's node, kept up to date by
    /// <see cref="Systems.Lanes.IslandCheckSystem"/> and applied by CustomLaneSystem.Islands.cs.
    /// Saved, because whether the player was asked cannot be worked out again after a load.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct IslandOpenWay : IBufferElementData, ISerializable
    {
        /// <summary>Places this close together are one. Lanes side by side are further apart.</summary>
        public const float kSamePlaceM = 0.75f;

        private const int kVersion = 1;

        /// <summary>Where the lane begins and ends, as <see cref="Game.Net.Lane"/> has it, and the
        /// places on the map: a road that was split or replaced has other path nodes there.</summary>
        public PathNode start;
        public PathNode end;
        public float3 from;
        public float3 to;
        /// <summary>A driveway vehicles come out of, whatever lane they join: only
        /// <see cref="start"/> and <see cref="from"/> count.</summary>
        public bool isDriveway;

        public static bool IsSamePlace(float3 a, float3 b) => math.distancesq(a.xz, b.xz) < kSamePlaceM * kSamePlaceM;

        /// <summary>Whether this is the way between these places. Also in the lane system's Burst
        /// job.</summary>
        public bool IsWay(PathNode start, PathNode end, float3 from, float3 to)
            => !isDriveway
               && ((this.start.EqualsIgnoreCurvePos(start) && this.end.EqualsIgnoreCurvePos(end)) || (IsSamePlace(this.from, from) && IsSamePlace(this.to, to)));

        /// <summary>Whether this is the driveway at this place.</summary>
        public bool IsDriveway(PathNode place, float3 at)
            => isDriveway && (start.EqualsIgnoreCurvePos(place) || IsSamePlace(from, at));

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(start);
            writer.Write(end);
            writer.Write(from);
            writer.Write(to);
            writer.Write(isDriveway);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out start);
            reader.Read(out end);
            reader.Read(out from);
            reader.Read(out to);
            reader.Read(out isDriveway);
        }
    }
}
