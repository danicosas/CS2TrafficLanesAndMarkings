using Colossal.Serialization.Entities;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Systems.Emission;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// User-drawn polygonal fill area at a road node, one buffer entry per closed area. Its
    /// vertices are the slice [firstVertex, firstVertex + vertexCount) of the node's
    /// <see cref="MarkingAreaVertex"/> buffer. <see cref="MarkingAreaEmissionSystem"/> turns
    /// each area into vanilla <c>Game.Areas.Area</c> entities.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct MarkingArea : IBufferElementData, ISerializable
    {
        public int styleId;
        // Hidden areas stay in the buffer, like MarkingSegment.visible.
        public bool visible;
        public int firstVertex;
        public int vertexCount;

        // Version 2. Surface: one game Area entity of styleId (MarkingAreaEmissionSystem).
        // Stripes, grid and chevron are painted with lines of fillLineStyle clipped to the outline
        // (MarkingFillEmissionSystem); styleId is kept for when the player switches back.
        public MarkingFillKind fillKind;
        // Stripe angle against the outline's longest edge, in degrees.
        public float fillAngleDeg;
        // Distance between neighbouring stripes, across the stripes, in metres.
        public float fillSpacingM;
        // A MarkingStyle value.
        public int fillLineStyle;

        // Version 3. Island: a raised block with a kerb (IslandRenderSystem), in metres. Nothing
        // drives over it: CustomLaneSystem.Islands.cs leaves out the lanes that cross it.
        public IslandSurface islandSurface;
        public float islandHeightM;
        // The ring of kerb stones around the surface; 0: the surface goes to the edge.
        public float kerbWidthM;
        // The corners of the outline are rounded by this much (MarkingAreaPiece has the result).
        public float cornerRadiusM;

        /// <summary>A raised island that is there, not hidden.</summary>
        public bool IsIsland => visible && fillKind == MarkingFillKind.Island;

        /// <summary>The fill as an island of this surface. One that never was an island gets the
        /// settings a new one has.</summary>
        public void MakeIsland(IslandSurface surface)
        {
            fillKind = MarkingFillKind.Island;
            islandSurface = surface;
            if (islandHeightM > 0f) return;
            islandHeightM = kDefaultIslandHeightM;
            kerbWidthM = kDefaultKerbWidthM;
            cornerRadiusM = kDefaultCornerRadiusM;
        }

        /// <summary>Takes the island settings of a file, within the limits of the panel's
        /// fields.</summary>
        public void SetIsland(IslandSurface surface, float heightM, float kerbM, float radiusM)
        {
            islandSurface = surface;
            islandHeightM = math.clamp(heightM, kMinIslandHeightM, kMaxIslandHeightM);
            kerbWidthM = math.clamp(kerbM, 0f, kMaxKerbWidthM);
            cornerRadiusM = math.clamp(radiusM, 0f, kMaxCornerRadiusM);
        }

        /// <summary>The area's slice of a vertex buffer with <paramref name="length"/> entries,
        /// <paramref name="end"/> not included.</summary>
        public void GetVertexRange(int length, out int first, out int end)
        {
            first = System.Math.Max(0, firstVertex);
            end = System.Math.Min(length, firstVertex + vertexCount);
        }

        public const float kDefaultFillAngleDeg = 45f;
        public const float kDefaultFillSpacingM = 1.5f;
        public const float kMinFillSpacingM = 0.5f;
        public const float kMaxFillSpacingM = 10f;

        // The first game's Intersection Marking Tool: 0.3 m high, sharp corners, both widths up to
        // 10 m. The height is limited as that of TLM's pavement line, whose kerb line gives the
        // width of the kerb.
        public const float kDefaultIslandHeightM = 0.3f;
        public const float kMinIslandHeightM = 0.05f;
        public const float kMaxIslandHeightM = 1f;
        public const float kDefaultKerbWidthM = 0.2f;
        public const float kMaxKerbWidthM = 10f;
        public const float kDefaultCornerRadiusM = 0f;
        public const float kMaxCornerRadiusM = 10f;

        private const int kVersion = 3;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(styleId);
            writer.Write(visible);
            writer.Write(firstVertex);
            writer.Write(vertexCount);
            writer.Write((byte)fillKind);
            writer.Write(fillAngleDeg);
            writer.Write(fillSpacingM);
            writer.Write(fillLineStyle);
            writer.Write((byte)islandSurface);
            writer.Write(islandHeightM);
            writer.Write(kerbWidthM);
            writer.Write(cornerRadiusM);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out styleId);
            reader.Read(out visible);
            reader.Read(out firstVertex);
            reader.Read(out vertexCount);
            if (version >= 2)
            {
                reader.Read(out byte kind);
                fillKind = (MarkingFillKind)kind;
                reader.Read(out fillAngleDeg);
                reader.Read(out fillSpacingM);
                reader.Read(out fillLineStyle);
            }
            else
            {
                // Version 1 areas are all surfaces.
                fillKind = MarkingFillKind.Surface;
                fillAngleDeg = kDefaultFillAngleDeg;
                fillSpacingM = kDefaultFillSpacingM;
                fillLineStyle = (int)MarkingStyle.Solid;
            }
            if (version >= 3)
            {
                reader.Read(out byte surface);
                islandSurface = (IslandSurface)surface;
                reader.Read(out islandHeightM);
                reader.Read(out kerbWidthM);
                reader.Read(out cornerRadiusM);
            }
            else
            {
                // There were no islands; a fill turned into one gets its settings then (MakeIsland).
                islandSurface = IslandSurface.Pavement;
                islandHeightM = 0f;
                kerbWidthM = 0f;
                cornerRadiusM = 0f;
            }
        }
    }

    /// <summary>How an area is filled. Saved as a byte in <see cref="MarkingArea.fillKind"/>;
    /// append only. An unknown value is drawn as <see cref="Surface"/>.</summary>
    public enum MarkingFillKind : byte
    {
        Surface = 0,
        // Parallel lines at fillAngleDeg.
        Stripes = 1,
        // Stripes at fillAngleDeg and at fillAngleDeg + 90°.
        Grid = 2,
        // V shapes: stripes at +fillAngleDeg on one side of the outline's axis and at
        // -fillAngleDeg on the other, meeting on the axis.
        Chevron = 3,
        // No paint: a raised block with a kerb, topped with MarkingArea.islandSurface.
        Island = 4,
    }

    /// <summary>What lies on top of a raised island: the five island looks of the first game's
    /// Intersection Marking Tool. Saved as a byte in <see cref="MarkingArea.islandSurface"/>; append
    /// only. An unknown value is drawn as <see cref="Pavement"/>.</summary>
    public enum IslandSurface : byte
    {
        Pavement = 0,
        Grass = 1,
        Gravel = 2,
        // Bare earth.
        Ruined = 3,
        // Rock.
        Cliff = 4,
    }

    /// <summary>What an area vertex is anchored to. Saved as a byte in
    /// <see cref="MarkingAreaVertex.kind"/>, so values are never renumbered.</summary>
    public enum AreaAnchorKind : byte
    {
        LaneEndpoint = 0,
        NodeCorner = 1,
        // A crossing of two lines. The reference is the packed (lineA, lineB, hitIndex) value from
        // MarkingIntersectionExtractor.Pack, which stays valid when lines are added or their
        // curvature changes.
        LineIntersection = 2,
    }

    /// <summary>How the edge from an area vertex to the next one is drawn. Saved as a byte in
    /// <see cref="MarkingAreaVertex.edgeToNext"/>.</summary>
    public enum AreaEdgeKind : byte
    {
        Straight = 0,    // chord between the two anchors
        LineBezier = 1,  // both anchors lie on the same MarkingLine: follow its curve
        // Both anchors are lane endpoints: the curve a line between the two would start with
        // (MarkingCurveBuilder.AdaptivePullFactor), which follows the bend of the road or, across a
        // junction, leads from the one road into the other. Without a line there; the ring of the
        // Roundabout builder has it (RingApron).
        Arc = 2,
    }

    /// <summary>
    /// One area polygon vertex, stored as a reference to a node anchor rather than a position so
    /// the polygon follows the road when lanes move. Areas own contiguous slices of this
    /// per-node buffer.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct MarkingAreaVertex : IBufferElementData, ISerializable
    {
        public AreaAnchorKind kind;
        // kind 2: packed (lineA, lineB, hitIndex) crossing reference, stable across loads.
        // kind 0/1 in version 1 saves: raw index into the extracted endpoint/corner list. That
        // order is not stable across loads (the game rebuilds lanes and extraction follows them),
        // so version 2 vertices use the refEdge/refGap/refPos identity below instead and this
        // index only resolves version 1 vertices.
        public int refIndex;
        public AreaEdgeKind edgeToNext;
        // Stable identity for kind 0/1, the same scheme that keeps MarkingLine valid across loads:
        //   kind 0: refEdgeA = the endpoint's road edge, refGap = its gap index;
        //   kind 1: refEdgeA/refEdgeB = the corner's edge pair (refEdgeB may be Null).
        // refPos is the world position at draw time; MarkingMotionSystem keeps it with the road when
        // that moves. It tells apart the two standalone kerb corners of one edge (both are edgeA +
        // Null) and recovers vertices whose road composition changed. refEdgeA == Entity.Null on
        // kind 0/1 marks a version 1 vertex.
        public Entity refEdgeA;
        public Entity refEdgeB;
        public int refGap;
        public float3 refPos;

        /// <summary>Version 1 lane-endpoint or corner vertex, still named by a raw list index.</summary>
        public bool IsLegacyIndexRef => kind != AreaAnchorKind.LineIntersection && refEdgeA == Entity.Null;

        private const int kVersion = 2;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write((byte)kind);
            writer.Write(refIndex);
            writer.Write((byte)edgeToNext);
            writer.Write(refEdgeA);
            writer.Write(refEdgeB);
            writer.Write(refGap);
            writer.Write(refPos);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out byte k);
            kind = (AreaAnchorKind)k;
            reader.Read(out refIndex);
            reader.Read(out byte e);
            edgeToNext = (AreaEdgeKind)e;
            if (version >= 2)
            {
                reader.Read(out refEdgeA);
                reader.Read(out refEdgeB);
                reader.Read(out refGap);
                reader.Read(out refPos);
            }
            else
            {
                refEdgeA = Entity.Null;
                refEdgeB = Entity.Null;
                refGap = 0;
                refPos = float3.zero;
            }
        }
    }

    /// <summary>
    /// Tag on every vanilla <c>Game.Areas.Area</c> entity spawned by
    /// <see cref="MarkingAreaEmissionSystem"/>, keyed by (node, areaIndex, pieceIndex). Emission
    /// diffs the areas that should exist against the tagged entities, like
    /// <see cref="TLMSegmentLink"/> does for lines.
    ///
    /// The key lives on the area entity rather than in a node buffer of spawned entities: an
    /// entity created through an EntityCommandBuffer is a placeholder until playback, so a stored
    /// reference is invalid on the next tick and the area would be respawned every frame.
    /// </summary>
    /// <remarks>
    /// Must be serialized. The game saves the spawned Area entities, and without the tag each
    /// load leaves an untagged copy: emission spawns a fresh fill on top, and hide/delete only
    /// affect the new one. Saves that predate the serialized tag are cleaned up by
    /// <see cref="MarkingAreaEmissionSystem"/> on load. Lines get away without it: the untagged
    /// copies of their sublanes are removed together with the node's other lanes when the node is
    /// rebuilt after load (see <see cref="TLMSegmentLink"/>).
    /// </remarks>
    public struct TLMAreaLink : IComponentData, ISerializable
    {
        public Entity node;
        public int areaIndex;
        // Piece of the area this entity renders (see MarkingAreaPiece.pieceIndex); currently
        // always 0, one piece per area.
        public int pieceIndex;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(node);
            writer.Write(areaIndex);
            writer.Write(pieceIndex);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out node);
            reader.Read(out areaIndex);
            reader.Read(out pieceIndex);
        }
    }
}
