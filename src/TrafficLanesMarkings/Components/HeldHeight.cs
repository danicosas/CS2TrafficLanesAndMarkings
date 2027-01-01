using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// On a road or node of a building that TLM keeps at its height
    /// (<see cref="Utilities.BuildingRoads.HoldHeight"/>): the stored height that does so is TLM's
    /// and not one of the building's asset, so it goes again with what needed it.
    /// </summary>
    public struct HeldHeight : IComponentData, ISerializable
    {
        /// <summary>Edit Network arranged the road (Even slope, Line, Circle), so it is held also
        /// without values of Junction Shape. Not used on nodes.</summary>
        public bool arranged;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(arranged);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out arranged);
        }
    }
}
