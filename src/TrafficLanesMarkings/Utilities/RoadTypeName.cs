using System;
using Game.Prefabs;
using Unity.Collections;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>A road type as a save names it: the prefab's type name and its name, see
    /// <see cref="RoadTypeLine"/> and <see cref="RoadTypeSpeed"/>.</summary>
    internal struct RoadTypeName : IEquatable<RoadTypeName>
    {
        public FixedString64Bytes type;
        public FixedString128Bytes name;

        public RoadTypeName(in RoadTypeLine entry) { type = entry.prefabType; name = entry.prefabName; }
        public RoadTypeName(in RoadTypeLinePaint entry) { type = entry.prefabType; name = entry.prefabName; }
        public RoadTypeName(in RoadTypeSpeed entry) { type = entry.prefabType; name = entry.prefabName; }

        public RoadTypeName(PrefabBase prefab)
        {
            type = default;
            type.CopyFromTruncated(prefab.GetType().Name);
            name = default;
            name.CopyFromTruncated(prefab.name);
        }

        public bool Equals(RoadTypeName other) => name.Equals(other.name) && type.Equals(other.type);
        public override bool Equals(object obj) => obj is RoadTypeName other && Equals(other);
        public override int GetHashCode() => name.GetHashCode() ^ type.GetHashCode();
        public override string ToString() => $"'{name}' ({type})";
    }
}
