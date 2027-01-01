using Colossal.Serialization.Entities;
using Unity.Entities;
using TrafficLanesMarkings.Geometry;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// User-drawn marking line at a road node, one buffer entry per line (endpoints, style and
    /// curvature). The drawn pieces live in the node's <see cref="MarkingSegment"/> buffer and
    /// point back by <c>lineIndex</c>; a line is split into several segments where it crosses
    /// other lines. A node with a non-empty MarkingLine buffer gets no vanilla markings.
    ///
    /// Endpoints use the gap-based identity of <see cref="MarkingEndpointExtractor"/>, the same
    /// as the legacy <see cref="MarkingPair"/>, so migration copies them field for field.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct MarkingLine : IBufferElementData, ISerializable
    {
        public Entity sourceEdge;
        public int sourceGapIndex;
        public Entity targetEdge;
        public int targetGapIndex;

        // Default style for new segments of this line (a MarkingStyle value).
        public int style;

        // Bezier control-point offset as a fraction of the chord (see MarkingCurveBuilder):
        // 0 = straight, 0.4 = default arc, 0.55 ≈ quarter circle. Negative: bows as on a road
        // that runs the other way.
        public float curvature;

        // Colour, width and the settings of the style, for all parts of the line; what it does not
        // have is as the style draws it.
        public MarkingLineLook look;

        // 5: look. 6: the objects of a line of objects, in the look.
        private const int kVersion = 6;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(sourceEdge);
            writer.Write(sourceGapIndex);
            writer.Write(targetEdge);
            writer.Write(targetGapIndex);
            writer.Write(style);
            writer.Write(curvature);
            look.Write(writer);
            look.WriteObjects(writer);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out sourceEdge);
            reader.Read(out sourceGapIndex);
            reader.Read(out targetEdge);
            reader.Read(out targetGapIndex);
            reader.Read(out style);
            // Version 3 lines have no curvature field and used this constant.
            if (version >= 4) reader.Read(out curvature);
            else curvature = MarkingCurveBuilder.kPullFactor;
            look = default;
            if (version >= 5) look.Read(reader);
            if (version >= 6) look.ReadObjects(reader);
        }
    }
}
