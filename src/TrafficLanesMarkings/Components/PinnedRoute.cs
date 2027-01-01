using Colossal.Serialization.Entities;
using Unity.Collections;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// A route the player pinned in the Adjust Roads window, to pick again later. The city's pinned
    /// routes are a buffer of these on the game's city entity, next to <see cref="RoadTypeSpeed"/>,
    /// and their roads the buffer of <see cref="PinnedRoad"/> beside it. PinnedRouteSystem owns
    /// both.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct PinnedRoute : IBufferElementData, ISerializable
    {
        /// <summary>Tells the city's pinned routes apart; 1 or more.</summary>
        public int id;
        public FixedString128Bytes name;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(id);
            writer.Write(name.ToString());
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out id);
            reader.Read(out string value);
            name = default;
            name.CopyFromTruncated(value ?? "");
        }
    }

    /// <summary>One road of a pinned route. The order of a route's roads says nothing:
    /// RouteUtils.Build puts them in line.</summary>
    [InternalBufferCapacity(0)]
    public struct PinnedRoad : IBufferElementData, ISerializable
    {
        /// <summary><see cref="PinnedRoute.id"/> of the route it belongs to.</summary>
        public int route;
        public Entity road;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(route);
            writer.Write(road);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out route);
            reader.Read(out road);
        }
    }
}
