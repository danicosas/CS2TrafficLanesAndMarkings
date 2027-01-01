using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Net;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.UI;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// Overlay of the Lane Connectors tool, drawn on the road through the vanilla
    /// <see cref="OverlayRenderSystem"/>.
    ///
    /// Selected junction (tool active): a marker where each lane meets it, square where
    /// there is a track and round for all others, filled for incoming lanes and hollow for
    /// outgoing ones, and a curve for every connection that exists: in the incoming lane's
    /// colour when the player made it, thin and grey when it is the game's. With an incoming lane selected, its curves stand out and the outgoing
    /// lanes it is connected to are filled in its colour. A track that is driven both ways has one
    /// marker: that of an incoming lane, or of an outgoing one where the selected track can lead
    /// to it. Red marks what needs attention:
    /// a lane nothing leads into or out of, and a connector the game could not build. A dashed red
    /// curve over the junction is a connection a raised island of the marking editor closes.
    ///
    /// Other junctions: the connections the player made, as coloured curves. Shown while the
    /// tool is active and, when the Overlays option is on, whenever the tool box is open.
    /// </summary>
    public partial class LaneConnectorOverlaySystem : GameSystemBase
    {
        private const float kSourceDiameter = 1.7f;
        private const float kTargetDiameter = 1.5f;
        private const float kHoverScale = 1.3f;
        private const float kMarkerOutline = 0.22f;
        private const float kCustomWidth = 0.45f;
        private const float kSelectedWidth = 0.7f;
        private const float kDefaultWidth = 0.22f;
        private const float kSummaryWidth = 0.4f;

        // One colour per incoming lane, in the order LaneConnectorUtils numbers them. No red:
        // red means a problem.
        private static readonly Color[] kPalette =
        {
            new Color(0.25f, 0.85f, 1.00f),
            new Color(1.00f, 0.70f, 0.20f),
            new Color(0.55f, 0.95f, 0.35f),
            new Color(0.95f, 0.45f, 0.95f),
            new Color(1.00f, 0.95f, 0.30f),
            new Color(0.45f, 0.60f, 1.00f),
            new Color(0.30f, 0.95f, 0.75f),
            new Color(1.00f, 0.60f, 0.70f),
        };
        private static readonly Color kDefaultLink = new Color(1f, 1f, 1f, 0.28f);
        private static readonly Color kTargetIdle = new Color(1f, 1f, 1f, 0.55f);
        private static readonly Color kTargetReady = new Color(1f, 1f, 1f, 0.95f);
        private static readonly Color kSelectedRim = new Color(1f, 1f, 1f, 1f);
        private static readonly Color kProblem = new Color(1.00f, 0.25f, 0.20f, 0.95f);
        private static readonly Color kNone = new Color(0f, 0f, 0f, 0f);

        private ToolSystem _toolSystem;
        private LaneConnectorToolSystem _tool;
        private OverlayRenderSystem _overlayRenderSystem;
        private TerrainSystem _terrainSystem;
        private TLMUISystem _uiSystem;
        private OverlayHeight _height;
        // Per-frame scratch: who has a way out of / into each lane end.
        private readonly List<ConnectorKinds> _linked = new List<ConnectorKinds>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _toolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            _tool = World.GetOrCreateSystemManaged<LaneConnectorToolSystem>();
            _overlayRenderSystem = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            _terrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            _uiSystem = World.GetOrCreateSystemManaged<TLMUISystem>();
        }

        protected override void OnUpdate()
        {
            bool active = _toolSystem.activeTool == _tool;
            bool persistent = !active && _uiSystem.ToolboxOpen
                && Mod.Settings != null && Mod.Settings.PersistentLaneConnectors
                && CitySettingsSystem.IsOn(Feature.LaneConnectors);
            if (!active && !persistent) return;
            var cam = Camera.main;
            if (cam == null) return;

            _height = new OverlayHeight(_terrainSystem);
            var buffer = _overlayRenderSystem.GetBuffer(out JobHandle deps);
            // Drawing happens on the main thread, so jobs still writing to the buffer finish first.
            deps.Complete();

            Entity selected = active ? _tool.SelectedNode : Entity.Null;
            var summary = _tool.GetSummary(cam.transform.position);
            for (int i = 0; i < summary.Count; i++)
            {
                // The selected junction is drawn in full below.
                if (summary[i].node == selected) continue;
                DrawCurve(buffer, WithAlpha(SourceColor(summary[i].sourceOrder), 0.7f), summary[i].curve, kSummaryWidth);
            }

            if (selected != Entity.Null) DrawSelected(buffer, selected);

            _overlayRenderSystem.AddBufferWriter(Dependency);
        }

        private void DrawSelected(OverlayRenderSystem.Buffer buffer, Entity node)
        {
            var ends = _tool.Ends;
            var links = _tool.Links;
            int selectedSource = _tool.SelectedSourceIndex;
            int hovered = _tool.HoveredEndIndex;

            _linked.Clear();
            for (int i = 0; i < ends.Count; i++) _linked.Add(ConnectorKinds.None);

            // Connections that exist. The game's own are drawn first so the player's lie on top.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < links.Count; i++)
                {
                    var link = links[i];
                    _linked[link.source] |= link.kinds;
                    _linked[link.target] |= link.kinds;
                    bool custom = _tool.IsOverridden(link.source, link.kinds);
                    if (custom != (pass == 1)) continue;

                    Color color;
                    float width;
                    if (custom)
                    {
                        bool ofSelection = link.source == selectedSource && (link.kinds & _tool.SelectedKinds) != 0;
                        color = WithAlpha(SourceColor(ends[link.source].order), selectedSource < 0 || ofSelection ? 0.95f : 0.3f);
                        width = ofSelection ? kSelectedWidth : kCustomWidth;
                    }
                    else
                    {
                        color = kDefaultLink;
                        width = kDefaultWidth;
                    }
                    DrawLink(buffer, color, width, ends[link.source], ends[link.target], link);
                }
            }

            var closed = _tool.ClosedByIsland;
            for (int i = 0; i < closed.Count; i++)
            {
                if (selectedSource >= 0 && closed[i].source != selectedSource) continue;
                buffer.DrawDashedCurve(kProblem, closed[i].curve, kCustomWidth, 1.2f, 0.8f);
            }

            // Connectors the game did not turn into a lane (a U-turn the road forbids, for
            // example): a red dashed line, so the player sees the click had no effect.
            if (EntityManager.HasBuffer<LaneConnector>(node))
            {
                var connectors = EntityManager.GetBuffer<LaneConnector>(node, isReadOnly: true);
                for (int c = 0; c < connectors.Length; c++)
                {
                    int source = -1, target = -1;
                    for (int i = 0; i < ends.Count; i++)
                    {
                        if (ends[i].isSource && ends[i].Is(connectors[c].sourceEdge, connectors[c].sourceLane)) source = i;
                        if (!ends[i].isSource && ends[i].Is(connectors[c].targetEdge, connectors[c].targetLane)) target = i;
                    }
                    if (source < 0 || target < 0) continue;
                    bool built = false;
                    for (int i = 0; i < links.Count && !built; i++)
                        built = links[i].source == source && links[i].target == target && (links[i].kinds & connectors[c].kind) != 0;
                    if (built || _tool.IsClosedByIsland(source, target, connectors[c].kind)) continue;
                    var from = LaneConnectorToolSystem.MarkerPosition(ends[source]);
                    var to = LaneConnectorToolSystem.MarkerPosition(ends[target]);
                    buffer.DrawDashedLine(kProblem, new Line3.Segment(from, to), kCustomWidth, 1.2f, 0.8f);
                }
            }

            // Markers.
            for (int i = 0; i < ends.Count; i++)
            {
                var end = ends[i];
                bool canConnect = !end.isSource && _tool.CanConnectSelection(i);
                if (end.twoway && end.isSource == IsShownAsTarget(ends, end)) continue;
                float3 position = LaneConnectorToolSystem.MarkerPosition(end);
                float scale = i == hovered && (end.isSource || canConnect) ? kHoverScale : 1f;
                var style = _height.StyleAt(position);

                if (end.isSource)
                {
                    Color color = SourceColor(end.order);
                    bool isSelected = i == selectedSource;
                    Color rim = IsCutOff(i, end) ? kProblem : (isSelected ? kSelectedRim : color);
                    float fill = isSelected ? 0.95f : (_tool.IsOverridden(i, end.kinds) ? 0.75f : 0.3f);
                    if (selectedSource >= 0 && !isSelected) fill *= 0.5f;
                    DrawMarker(buffer, rim, WithAlpha(color, fill), isSelected ? kMarkerOutline * 1.6f : kMarkerOutline,
                        style, end, position, kSourceDiameter * scale * (isSelected ? 1.15f : 1f));
                }
                else
                {
                    Color rim = IsCutOff(i, end) ? kProblem : (canConnect ? kTargetReady : kTargetIdle);
                    Color fill = kNone;
                    if (selectedSource >= 0 && _tool.IsConnectedToSelection(i))
                        fill = WithAlpha(SourceColor(ends[selectedSource].order), 0.9f);
                    DrawMarker(buffer, rim, fill, kMarkerOutline, style, end, position, kTargetDiameter * scale);
                }
            }
        }

        /// <summary>Whether a track that is driven both ways gets the marker of an outgoing lane:
        /// the selected track can lead to it.</summary>
        private bool IsShownAsTarget(IReadOnlyList<LaneEnd> ends, in LaneEnd track)
        {
            for (int i = 0; i < ends.Count; i++)
                if (!ends[i].isSource && ends[i].lane == track.lane) return _tool.CanConnectSelection(i);
            return false;
        }

        /// <summary>Whether nothing leads out of the incoming lane, or into the outgoing one. On a
        /// lane that cars and trams share, trams count only where the game could connect the
        /// track: a track often just ends at a junction where the road goes on.</summary>
        private bool IsCutOff(int index, in LaneEnd end)
        {
            if (end.roadTypes != RoadTypes.None && (_linked[index] & ConnectorKinds.Road) == 0) return true;
            if (end.trackTypes == TrackTypes.None || (_linked[index] & ConnectorKinds.Track) != 0) return false;
            return end.roadTypes == RoadTypes.None || _tool.IsTrackOpen(index);
        }

        /// <summary>Square for a lane with a track, round for any other. A lane that cars and trams
        /// share is round while the selected lane is picked for cars alone: its track does not
        /// count then.</summary>
        private void DrawMarker(OverlayRenderSystem.Buffer buffer, Color rim, Color fill, float outline, OverlayRenderSystem.StyleFlags style,
            in LaneEnd end, float3 position, float size)
        {
            bool track = end.trackTypes != TrackTypes.None
                && (end.roadTypes == RoadTypes.None || _tool.SelectedKinds != ConnectorKinds.Road);
            if (!track)
            {
                buffer.DrawCircle(rim, fill, outline, style, new float2(0f, 1f), position, size);
                return;
            }
            float3 half = end.direction * (size * 0.5f);
            buffer.DrawLine(rim, fill, outline, style, new Line3.Segment(position - half, position + half), size, new float2(0f, 0f));
        }

        // A connection from marker to marker: a stub up the incoming lane, the junction lane's
        // own curve, a stub down the outgoing lane. Lanes joined directly have no curve.
        private void DrawLink(OverlayRenderSystem.Buffer buffer, Color color, float width, in LaneEnd source, in LaneEnd target, in LaneLink link)
        {
            float3 from = LaneConnectorToolSystem.MarkerPosition(source);
            float3 to = LaneConnectorToolSystem.MarkerPosition(target);
            if (link.direct)
            {
                DrawCurve(buffer, color, NetUtils.StraightCurve(from, to), width);
                return;
            }
            DrawCurve(buffer, color, NetUtils.StraightCurve(from, link.curve.a), width);
            DrawCurve(buffer, color, link.curve, width);
            DrawCurve(buffer, color, NetUtils.StraightCurve(link.curve.d, to), width);
        }

        private void DrawCurve(OverlayRenderSystem.Buffer buffer, Color color, Bezier4x3 curve, float width)
        {
            if (math.distancesq(curve.a, curve.d) < 0.0001f) return;
            // At the lane's own height, not projected onto the terrain: junction lanes carry
            // their real height, on the ground and on bridges alike. Same call as the marking
            // overlay's curves.
            buffer.DrawCurve(color, curve, width);
        }

        private static Color SourceColor(int order) => kPalette[((order % kPalette.Length) + kPalette.Length) % kPalette.Length];

        private static Color WithAlpha(Color color, float alpha) => new Color(color.r, color.g, color.b, alpha);
    }
}
