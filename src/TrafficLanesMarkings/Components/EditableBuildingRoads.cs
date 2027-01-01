using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// The roads of this building may be changed with TLM's tools while they stay the building's
    /// (Edit Network, Unlock: a click on a road that cannot leave its building). Sits on the
    /// building itself, for its upgrades too, and goes away with it. It is read through
    /// <see cref="Utilities.BuildingRoads.IsLocked"/>.
    /// </summary>
    public struct EditableBuildingRoads : IComponentData, ISerializable
    {
        public bool editable;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(editable);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out editable);
        }
    }
}
