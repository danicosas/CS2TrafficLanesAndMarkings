using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// Where a road ran that the player unlocked (Edit Network, Unlock); a buffer of these sits on
    /// the building it belonged to. The game builds all roads of a building again when its
    /// construction ends and each time it levels up; UnlockedRoadSystem leaves these out. It names
    /// no road: the player can change or remove an unlocked road, and the building still must not
    /// build it again.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct UnlockedRoad : IBufferElementData, ISerializable
    {
        /// <summary>The middle line of the road, seen from the building.</summary>
        public Bezier4x3 curve;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(curve.a);
            writer.Write(curve.b);
            writer.Write(curve.c);
            writer.Write(curve.d);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out float3 a);
            reader.Read(out float3 b);
            reader.Read(out float3 c);
            reader.Read(out float3 d);
            curve = new Bezier4x3(a, b, c, d);
        }
    }
}
