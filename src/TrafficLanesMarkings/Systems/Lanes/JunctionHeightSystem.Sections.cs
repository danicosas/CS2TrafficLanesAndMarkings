using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    // Stretch and twist (RoadEndSection). First a road with values is widened and tilted from its
    // one end to its other; then the junctions at both ends follow. The surface of a junction is
    // moved as its road ends are, blended by distance, so what met before still meets. A road that
    // simply runs on into the other, where the game leaves no junction between them, goes along
    // with it: both would otherwise end in a step.
    //
    // The game builds a road's part of a junction against the edges of the roads beside it, also
    // those it does not build again, and takes the heights of a road end from what is there when
    // it builds only some of the roads (GeometrySystem.cs 441-458). The middle of the junction it
    // takes from the surfaces of all its roads (FindIntersectionPos, 3159-3186). It must not take
    // what was moved here for its own, or that would be moved once more. So the game's own edges
    // and surfaces are kept, and put back while it works (JunctionRestoreSystem), as the mod Road
    // Banking does. They are not saved: after a load the game builds every road.
    public partial class JunctionHeightSystem
    {
        // Two road ends cut along the same line, within some 25 degrees, are one road that runs on.
        private const float kRunsOn = -0.9f;

        // The roads whose edges were moved to the side or tilted here, as the game built them.
        private readonly Dictionary<Entity, EdgeGeometry> _game = new Dictionary<Entity, EdgeGeometry>();
        // The same roads as they were left here, while the game works.
        private readonly Dictionary<Entity, EdgeGeometry> _kept = new Dictionary<Entity, EdgeGeometry>();
        private readonly List<Entity> _gone = new List<Entity>();
        // The same for the part of a junction's surface that belongs to an end of a road or path,
        // wherever it was changed here.
        private readonly Dictionary<(Entity edge, bool atStart), EdgeNodeGeometry> _gameSurfaces = new Dictionary<(Entity edge, bool atStart), EdgeNodeGeometry>();
        private readonly Dictionary<(Entity edge, bool atStart), EdgeNodeGeometry> _keptSurfaces = new Dictionary<(Entity edge, bool atStart), EdgeNodeGeometry>();
        private readonly List<(Entity edge, bool atStart)> _goneSurfaces = new List<(Entity edge, bool atStart)>();
        // Paths the game built this frame.
        private readonly List<Entity> _builtPaths = new List<Entity>();

        /// <summary>Whether a road end anywhere has values, so that roads can have another width
        /// than their type or lean to a side.</summary>
        internal bool HasValues => !_shapeQuery.IsEmptyIgnoreFilter;

        /// <summary>Before the game's geometry system, or the one of another mod in its place: gives
        /// it back its own edges and surfaces.</summary>
        internal void RestoreGame()
        {
            if ((_game.Count == 0 && _gameSurfaces.Count == 0) || (!_checkAll && _updatedQuery.IsEmptyIgnoreFilter)) return;
            _gone.Clear();
            foreach (var road in _game)
            {
                if (!EntityManager.HasComponent<EdgeGeometry>(road.Key) || EntityManager.HasComponent<Deleted>(road.Key))
                {
                    _gone.Add(road.Key);
                    continue;
                }
                _kept[road.Key] = EntityManager.GetComponentData<EdgeGeometry>(road.Key);
                EntityManager.SetComponentData(road.Key, road.Value);
            }
            for (int i = 0; i < _gone.Count; i++) _game.Remove(_gone[i]);

            _goneSurfaces.Clear();
            foreach (var end in _gameSurfaces)
            {
                Entity edge = end.Key.edge;
                if (!EntityManager.HasComponent<EdgeGeometry>(edge) || EntityManager.HasComponent<Deleted>(edge))
                {
                    _goneSurfaces.Add(end.Key);
                    continue;
                }
                _keptSurfaces[end.Key] = SurfaceOf(edge, end.Key.atStart);
                SetSurface(edge, end.Key.atStart, end.Value);
            }
            for (int i = 0; i < _goneSurfaces.Count; i++) _gameSurfaces.Remove(_goneSurfaces[i]);
        }

        /// <summary>After it: the roads the game did not build get back what they had. The others
        /// are worked out anew.</summary>
        private void PutBack(bool all)
        {
            foreach (var road in _kept)
            {
                if (all || EntityManager.HasComponent<Updated>(road.Key)) _game.Remove(road.Key);
                else EntityManager.SetComponentData(road.Key, road.Value);
            }
            _kept.Clear();

            foreach (var end in _keptSurfaces)
            {
                Entity edge = end.Key.edge;
                if (all || EntityManager.HasComponent<Updated>(edge))
                {
                    _gameSurfaces.Remove(end.Key);
                    continue;
                }
                SetSurface(edge, end.Key.atStart, end.Value);
                // The game just measured the junctions it built, with its own surfaces in place.
                var ends = EntityManager.GetComponentData<Edge>(edge);
                Entity node = end.Key.atStart ? ends.m_Start : ends.m_End;
                if (!EntityManager.HasComponent<Updated>(node) || !EntityManager.TryGetComponent(node, out NodeGeometry nodeGeometry)) continue;
                nodeGeometry.m_Bounds |= end.Value.m_Bounds;
                EntityManager.SetComponentData(node, nodeGeometry);
            }
            _keptSurfaces.Clear();
        }

        /// <summary>Remembers a surface as the game built it, before the first change to it.</summary>
        private void KeepSurface(in End end, in EdgeNodeGeometry surface)
        {
            if (!_gameSurfaces.ContainsKey((end.edge, end.atStart))) _gameSurfaces.Add((end.edge, end.atStart), surface);
        }

        /// <summary>The road as the game built it.</summary>
        private EdgeGeometry GameGeometry(Entity edge)
            => _game.TryGetValue(edge, out var geometry) ? geometry : EntityManager.GetComponentData<EdgeGeometry>(edge);

        /// <summary>Widens and tilts a road the game just built, and takes the paths at its sides
        /// along.</summary>
        private void ApplySections(Entity edge, in Edge ends, bool all)
        {
            RoadEndValues start = SectionOf(edge, true, ends.m_Start);
            RoadEndValues end = SectionOf(edge, false, ends.m_End);
            if ((!start.HasSection && !end.HasSection) || JunctionShapeUtils.GetLock(EntityManager, edge) != RoadEndLock.None) return;

            var game = EntityManager.GetComponentData<EdgeGeometry>(edge);
            var geometry = game;
            RoadEndSection.Apply(ref geometry, start, end);
            Measure(ref geometry.m_Start);
            Measure(ref geometry.m_End);
            WidenRoad(ref geometry, EntityManager.GetComponentData<Composition>(edge));
            EntityManager.SetComponentData(edge, geometry);
            _game[edge] = game;
            MoveSidePaths(edge, game, game, geometry, all, -1);
        }

        /// <summary>The paths built this frame beside a road that was not: the game ran them up to
        /// its own edge of that road, or past the end of the road to its own surface of the
        /// junction there, and both have their changes back since. Paths beside a road that was
        /// built are done with that road (<see cref="MoveSidePaths"/>).</summary>
        private void MeetStandingRoads()
        {
            if (_game.Count == 0 && _gameSurfaces.Count == 0) return;
            for (int i = 0; i < _builtPaths.Count; i++)
            {
                var ends = EntityManager.GetComponentData<Edge>(_builtPaths[i]);
                MeetStandingRoad(new End { edge = _builtPaths[i], atStart = true }, ends.m_Start);
                MeetStandingRoad(new End { edge = _builtPaths[i] }, ends.m_End);
            }
        }

        private void MeetStandingRoad(in End path, Entity node)
        {
            // It went along with a road or a junction already.
            if (_gameSurfaces.ContainsKey((path.edge, path.atStart))) return;
            var surface = SurfaceOf(path.edge, path.atStart);
            Entity road = SideRoadOf(node, surface.m_Left.m_Right.d.xz);
            if (road == Entity.Null || EntityManager.HasComponent<Updated>(road)) return;
            if (!_game.ContainsKey(road) && !_gameSurfaces.ContainsKey((road, true)) && !_gameSurfaces.ContainsKey((road, false))) return;
            if (!EntityManager.TryGetComponent(node, out NodeGeometry nodeGeometry)) return;

            KeepSurface(path, surface);
            Follow(ref surface.m_Left.m_Left, StandingMove(road, surface.m_Left.m_Left.d.xz));
            Follow(ref surface.m_Left.m_Right, StandingMove(road, surface.m_Left.m_Right.d.xz));
            Follow(ref surface.m_Right.m_Left, StandingMove(road, surface.m_Right.m_Left.d.xz));
            Follow(ref surface.m_Right.m_Right, StandingMove(road, surface.m_Right.m_Right.d.xz));
            Follow(ref surface.m_Middle, StandingMove(road, surface.m_Middle.d.xz));
            WriteSurface(path, surface, EntityManager.GetComponentData<Composition>(path.edge), ref nodeGeometry.m_Bounds);
            EntityManager.SetComponentData(node, nodeGeometry);
        }

        /// <summary>The road the game ran a path up to that ends at the node: the nearest of those
        /// that pass it (GeometrySystem, FindTargetSegments).</summary>
        private Entity SideRoadOf(Entity node, float2 place)
        {
            Entity road = Entity.Null;
            float nearest = float.MaxValue;
            bool preview = EntityManager.TryGetComponent(node, out Temp temp);
            FindSideRoad(node, preview, place, ref road, ref nearest);
            if (preview && temp.m_Original != Entity.Null) FindSideRoad(temp.m_Original, preview, place, ref road, ref nearest);
            return road;
        }

        private void FindSideRoad(Entity node, bool preview, float2 place, ref Entity road, ref float nearest)
        {
            if (!EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> edges)) return;
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (EndsAt(edge, node, preview, out _) || !Counts(edge, preview)) continue;
                float distance = DistanceTo(GameGeometry(edge), place, out _, out _, out _);
                if (distance >= nearest) continue;
                nearest = distance;
                road = edge;
            }
        }

        /// <summary>How far a place at the side of a road was moved from where the game had it. Past
        /// the end of the road the nearest outer curve of the junction's surface counts, as in the
        /// game (GeometrySystem, CheckNodeCurves).</summary>
        private float3 StandingMove(Entity road, float2 place)
        {
            var game = GameGeometry(road);
            float nearest = DistanceTo(game, place, out bool inStart, out bool left, out float t);
            float3 move = MathUtils.Position(EdgeCurve(EntityManager.GetComponentData<EdgeGeometry>(road), inStart, left), t) - MathUtils.Position(EdgeCurve(game, inStart, left), t);
            if (!IsPastEnd(inStart, t)) return move;

            var ends = EntityManager.GetComponentData<Edge>(road);
            Entity node = inStart ? ends.m_Start : ends.m_End;
            if (!EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> edges)) return move;
            Layer layers = LayersOf(road);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (!EndsAt(edge, node, false, out bool atStart) || (LayersOf(edge) & layers) == 0) continue;
                var now = SurfaceOf(edge, atStart);
                if (!_gameSurfaces.TryGetValue((edge, atStart), out var before)) before = now;
                CheckCurve(before.m_Left.m_Left, now.m_Left.m_Left, place, ref nearest, ref move);
                CheckCurve(before.m_Right.m_Right, now.m_Right.m_Right, place, ref nearest, ref move);
            }
            return move;
        }

        private static void CheckCurve(in Bezier4x3 before, in Bezier4x3 now, float2 place, ref float nearest, ref float3 move)
        {
            float distance = MathUtils.Distance(before.xz, place, out float t);
            if (distance >= nearest) return;
            nearest = distance;
            move = MathUtils.Position(now, t) - MathUtils.Position(before, t);
        }

        /// <summary>The values of a road end that count: none where the game keeps the junction
        /// flat or at a fixed size.</summary>
        private RoadEndValues SectionOf(Entity edge, bool atStart, Entity node)
        {
            if (!TryGetShape(edge, atStart, EntityManager.GetComponentData<Curve>(edge).m_Bezier, out RoadEndShape shape)) return default;
            var values = atStart ? shape.start : shape.end;
            return values.HasSection && !IsKeptFlat(node) ? values : default;
        }

        /// <summary>The same test as in <see cref="CollectEnds"/>.</summary>
        private bool IsKeptFlat(Entity node)
        {
            bool preview = EntityManager.TryGetComponent(node, out Temp temp);
            return HasForcedEnd(node, preview) || (preview && temp.m_Original != Entity.Null && HasForcedEnd(temp.m_Original, preview));
        }

        private bool HasForcedEnd(Entity node, bool preview)
        {
            if (!EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> edges)) return false;
            for (int i = 0; i < edges.Length; i++)
            {
                if (EndsAt(edges[i].m_Edge, node, preview, out bool atStart) && IsForced(edges[i].m_Edge, atStart)) return true;
            }
            return false;
        }

        /// <summary>Two corners in one place, of roads that run on into each other: they stay in
        /// one place. Two that are both moved meet in the middle.</summary>
        private void JoinSideways(int i, int j)
        {
            float2 move = _corners[i].move.xz;
            float2 other = _corners[j].move.xz;
            bool one = math.any(move != 0f), two = math.any(other != 0f);
            if ((!one && !two) || math.dot(AcrossOf(i / 2), AcrossOf(j / 2)) > kRunsOn) return;
            move = one && two ? (move + other) * 0.5f : one ? move : other;
            MoveSideways(i, move);
            MoveSideways(j, move);
        }

        private float2 AcrossOf(int end) => math.normalizesafe(_corners[end * 2 + 1].game.xz - _corners[end * 2].game.xz);

        private void MoveSideways(int index, float2 move)
        {
            Corner corner = _corners[index];
            float height = corner.plane.At(corner.place);
            corner.move.xz = move;
            corner.place = corner.game.xz + move;
            // Left to the game, it keeps its height.
            if (_ends[index / 2].fixedHeight) corner.plane.height += height - corner.plane.At(corner.place);
            corner.change = corner.Height - corner.game.y;
            _corners[index] = corner;
        }

        /// <summary>How far stretch and twist move a place at a road end, between its two
        /// corners.</summary>
        private float3 MoveOf(int end, float2 place)
        {
            Corner left = _corners[end * 2];
            Corner right = _corners[end * 2 + 1];
            float2 across = right.game.xz - left.game.xz;
            float t = math.dot(place - left.game.xz, across) / math.max(kNearest, math.lengthsq(across));
            return math.lerp(left.move, right.move, math.saturate(t));
        }

        /// <summary>How far they move a place inside the junction: as each road end does, the
        /// nearer the more. Where two roads run on into each other, that is what both do.</summary>
        private float3 MoveAt(float2 place)
        {
            float3 sum = default;
            float weights = 0f;
            for (int i = 0; i < _corners.Count; i++)
            {
                if (_corners[i].side) continue;
                float weight = 1f / math.max(kNearest, math.distancesq(place, _corners[i].game.xz));
                sum += MoveOf(i / 2, place) * weight;
                weights += weight;
            }
            return weights > 0f ? sum / weights : default;
        }

        /// <summary>How far the edge of the junction's surface was moved at a place.</summary>
        private float3 SurfaceMoveAt(float2 place)
        {
            float3 move = MoveAt(place);
            if (_sloped) move.y = ChangeAt(place);
            return move;
        }
    }
}
