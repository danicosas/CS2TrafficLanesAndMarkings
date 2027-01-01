using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Junction Shape: the heights of a junction where a road end has a slope set, and the road
    /// ends with a stretch or a twist (JunctionHeightSystem.Sections.cs). Runs right after the
    /// game's GeometrySystem and before everything that reads what that built (lanes, pillars,
    /// terrain, rendering), and corrects the finished geometry of those junctions only.
    ///
    /// The road curves carry the slopes as far as they can (<see cref="RoadEndCurve"/>). What they
    /// cannot carry, by GeometrySystem.cs:
    ///   - on the ground the game evens the slopes at a junction out, so one road end changes the
    ///     others (NodeGeometry.m_Offset, 116-168 and 507-531);
    ///   - both edges of a road end get one height (the curve, and SurfaceConnection's offset,
    ///     428-440), so a side road cannot tilt with the junction;
    ///   - road ends side by side are pulled together where they differ too much
    ///     (FlattenNodeGeometryJob).
    ///
    /// So the edges of each road end get the height and slope of the plane they belong on
    /// (<see cref="JunctionHeights"/>), and the surface between them blends those planes by
    /// distance. All of it is worked out from the curves, the junction and the road ends that are
    /// left to the game, which are never written, so building a junction again, or only one of its
    /// roads, gives the same. Paths that end at the junction or at the side of one of its roads
    /// are moved along.
    ///
    /// Previews of the game's road tool show the junction the same way: their roads take the
    /// values of the roads they stand for, and nothing is saved on them. Junctions the game keeps
    /// flat or at a fixed size are left alone, and so are road ends without a value and roads that
    /// cannot be shaped: the junction meets those where they are. Only where the corner of such a
    /// road is also that of a twisted or widened one does it go along with it.
    /// </summary>
    public partial class JunctionHeightSystem : GameSystemBase
    {
        // Corners of two roads this close are one place, and get one height.
        private const float kSamePlace = 0.2f;
        // Keeps the blending finite on a corner itself. Square metres.
        private const float kNearest = 0.01f;
        // A preview road is the one it stands for at an end that has not moved further.
        private const float kPreviewDistance = 0.5f;
        // An edge this close to its corner is on it. More than the rounding of a height.
        private const float kMoved = 0.005f;

        /// <summary>A road end, or the end of a path, at the junction.</summary>
        private struct End
        {
            public Entity edge;
            public bool atStart;
            /// <summary>The game built it this frame.</summary>
            public bool built;
            /// <summary>Its height is the game's: no slope is set, or it cannot be
            /// shaped.</summary>
            public bool fixedHeight;
            /// <summary>It has a stretch or a twist.</summary>
            public bool hasSection;
            /// <summary>The game runs it up to the side of the road that goes through.</summary>
            public bool side;
        }

        /// <summary>A corner of a road end: where the game put it, how far stretch and twist move
        /// it from there, the plane its edge lies on before the twist, and how much higher it ends
        /// up than the game put it.</summary>
        private struct Corner
        {
            public float3 game;
            public float3 move;
            public float2 place;
            public HeightPlane plane;
            public float change;
            public bool side;

            public float Height => plane.At(place) + move.y;
        }

        private EntityQuery _updatedQuery;
        private EntityQuery _shapeQuery;
        private bool _checkAll;
        // A road end at the junction being corrected has a slope set, so all its heights are worked
        // out from the planes. Otherwise the game's heights stay, and only what twists moves.
        private bool _sloped;
        private readonly HashSet<Entity> _nodes = new HashSet<Entity>();
        private readonly List<End> _ends = new List<End>();
        private readonly List<End> _paths = new List<End>();
        private readonly List<RoadEndHeight> _heights = new List<RoadEndHeight>();
        // Two per road end: left, right.
        private readonly List<Corner> _corners = new List<Corner>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _updatedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<EdgeGeometry>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            _shapeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<EdgeGeometry>(), ComponentType.ReadOnly<RoadEndShape>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
        }

        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            // Of the city before.
            _game.Clear();
            _kept.Clear();
            _gameSurfaces.Clear();
            _keptSurfaces.Clear();
            CheckAll();
        }

        /// <summary>The game builds every road of the city in this frame or the next: after a load,
        /// and when its geometry system is switched on again.</summary>
        public void CheckAll() => _checkAll = true;

        protected override void OnUpdate()
        {
            bool all = _checkAll;
            _checkAll = false;
            PutBack(all);
            if (_shapeQuery.IsEmptyIgnoreFilter) return;
            var query = all ? _shapeQuery : _updatedQuery;
            if (query.IsEmptyIgnoreFilter) return;

            _nodes.Clear();
            _builtPaths.Clear();
            using (var edges = query.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    var ends = EntityManager.GetComponentData<Edge>(edges[i]);
                    _nodes.Add(ends.m_Start);
                    _nodes.Add(ends.m_End);
                    ApplySections(edges[i], ends, all);
                    if (!all && IsPath(edges[i])) _builtPaths.Add(edges[i]);
                }
            }
            foreach (Entity node in _nodes)
            {
                if (HasShape(node) && EntityManager.HasComponent<NodeGeometry>(node)) Correct(node, all);
            }
            MeetStandingRoads();
        }

        /// <summary>A quick first look, for the many junctions without any values: whether a road
        /// at the junction, or at the one a preview stands for, has some.</summary>
        private bool HasShape(Entity node)
        {
            if (!EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> edges)) return false;
            for (int i = 0; i < edges.Length; i++)
            {
                if (EntityManager.HasComponent<RoadEndShape>(edges[i].m_Edge)) return true;
            }
            return EntityManager.TryGetComponent(node, out Temp temp) && temp.m_Original != Entity.Null && HasShape(temp.m_Original);
        }

        private void Correct(Entity node, bool all)
        {
            if (!CollectEnds(node, all)) return;

            float3 centre = EntityManager.GetComponentData<Node>(node).m_Position;
            var nodeGeometry = EntityManager.GetComponentData<NodeGeometry>(node);
            centre.y = nodeGeometry.m_Position;
            JunctionHeights.Solve(_heights, centre);
            PlaceCorners();

            for (int i = 0; i < _ends.Count; i++)
            {
                if (_ends[i].built) Write(i, all, ref nodeGeometry.m_Bounds);
                else nodeGeometry.m_Bounds |= SurfaceOf(_ends[i].edge, _ends[i].atStart).m_Bounds;
            }
            for (int i = 0; i < _paths.Count; i++) FollowSurface(_paths[i], ref nodeGeometry.m_Bounds);
            EntityManager.SetComponentData(node, nodeGeometry);
        }

        /// <summary>The road ends at the junction and what they are set to, found the way the
        /// game's EdgeIterator does. False when none has a slope, a stretch or a twist, or the game
        /// keeps the junction flat.</summary>
        private bool CollectEnds(Entity node, bool all)
        {
            _ends.Clear();
            _paths.Clear();
            _heights.Clear();
            _sloped = false;
            bool any = false;
            bool preview = EntityManager.TryGetComponent(node, out Temp temp);
            if (preview && (temp.m_Flags & TempFlags.Delete) != 0) return false;
            var layers = LayersOf(node);
            if (!Collect(node, layers, all, preview, ref any)) return false;
            // A preview junction is made of preview roads and the real ones it does not touch.
            if (preview && temp.m_Original != Entity.Null && EntityManager.HasBuffer<ConnectedEdge>(temp.m_Original)
                && !Collect(temp.m_Original, layers, all, preview, ref any)) return false;
            return any;
        }

        private bool Collect(Entity node, Layer layers, bool all, bool preview, ref bool any)
        {
            var edges = EntityManager.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (!EndsAt(edge, node, preview, out bool atStart)) continue;
                if (IsForced(edge, atStart)) return false;

                var end = new End { edge = edge, atStart = atStart, built = all || EntityManager.HasComponent<Updated>(edge) };
                Layer own = LayersOf(edge);
                if ((own & layers) == 0)
                {
                    if (IsPath(own) && end.built) _paths.Add(end);
                    continue;
                }
                var height = HeightOf(edge, atStart);
                bool locked = JunctionShapeUtils.GetLock(EntityManager, edge) != RoadEndLock.None;
                end.fixedHeight = !height.values.HasSlope || locked;
                end.hasSection = height.values.HasSection && !locked;
                _sloped |= height.values.HasSlope;
                any |= height.values.HasSlope || end.hasSection;
                if (EntityManager.TryGetComponent(edge, out SurfaceConnection connection))
                    end.side = (atStart ? connection.m_Start : connection.m_End).m_CrossRole == CrossRole.Side;
                _ends.Add(end);
                _heights.Add(height);
            }
            return true;
        }

        /// <summary>Whether the edge counts at the node, and which of its ends is there.</summary>
        private bool EndsAt(Entity edge, Entity node, bool preview, out bool atStart)
        {
            atStart = false;
            if (!Counts(edge, preview)) return false;
            var ends = EntityManager.GetComponentData<Edge>(edge);
            atStart = ends.m_Start == node;
            return atStart || ends.m_End == node;
        }

        /// <summary>Whether the edge is there, and in a preview not hidden or about to go.</summary>
        private bool Counts(Entity edge, bool preview)
        {
            if (!EntityManager.HasComponent<EdgeGeometry>(edge) || EntityManager.HasComponent<Deleted>(edge)) return false;
            return !preview || !(EntityManager.HasComponent<Hidden>(edge)
                || (EntityManager.TryGetComponent(edge, out Temp temp) && (temp.m_Flags & TempFlags.Delete) != 0));
        }

        /// <summary>The game keeps the junction at this road end flat or at a fixed size.</summary>
        private bool IsForced(Entity edge, bool atStart)
        {
            const CompositionFlags.General kForced = CompositionFlags.General.Roundabout | CompositionFlags.General.LevelCrossing | CompositionFlags.General.FixedNodeSize;
            return (JunctionShapeUtils.NodeFlags(EntityManager, edge, atStart) & kForced) != 0;
        }

        private Layer LayersOf(Entity entity)
            => EntityManager.TryGetComponent(EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab, out NetGeometryData geometry) ? geometry.m_MergeLayers : Layer.None;

        private bool IsPath(Entity edge) => IsPath(LayersOf(edge));

        private static bool IsPath(Layer layers) => (layers & (Layer.Pathway | Layer.MarkerPathway)) != 0;

        private RoadEndHeight HeightOf(Entity edge, bool atStart)
        {
            Bezier4x3 curve = EntityManager.GetComponentData<Curve>(edge).m_Bezier;
            return TryGetShape(edge, atStart, curve, out RoadEndShape shape)
                ? JunctionShapeUtils.ReadHeight(EntityManager, edge, atStart, shape.road, atStart ? shape.start : shape.end)
                : JunctionShapeUtils.ReadHeight(EntityManager, edge, atStart, curve, default);
        }

        private bool TryGetShape(Entity edge, bool atStart, Bezier4x3 curve, out RoadEndShape shape)
        {
            if (EntityManager.TryGetComponent(edge, out shape)) return true;
            if (!EntityManager.TryGetComponent(edge, out Temp temp) || temp.m_Original == Entity.Null
                || !EntityManager.TryGetComponent(temp.m_Original, out shape)) return false;
            float2 now = atStart ? curve.a.xz : curve.d.xz;
            float2 before = atStart ? shape.applied.a.xz : shape.applied.d.xz;
            return math.distance(now, before) < kPreviewDistance;
        }

        /// <summary>Puts the corners of all road ends on their planes, and to the sides and heights
        /// that stretch and twist give them.</summary>
        private void PlaceCorners()
        {
            _corners.Clear();
            for (int i = 0; i < _ends.Count; i++)
            {
                End end = _ends[i];
                var geometry = GameGeometry(end.edge);
                JunctionShapeUtils.CornersOf(geometry, end.atStart, out float3 left, out float3 right);
                // What the game raises the end of a road by where its surface meets another one's.
                float raise = 0f;
                if (EntityManager.TryGetComponent(end.edge, out SurfaceConnection connection))
                {
                    raise = SurfaceConnectionHelpers.LimitHeightOffset(
                        (end.atStart ? connection.m_Start : connection.m_End).m_HeightOffset,
                        end.atStart ? geometry.m_Start : geometry.m_End,
                        EntityManager.GetComponentData<NetGeometryData>(EntityManager.GetComponentData<PrefabRef>(end.edge).m_Prefab));
                }
                var values = _heights[i].values;
                float3 move = end.hasSection ? RoadEndSection.MoveRight(left, right, values.stretch, values.twist) : default;
                _corners.Add(MakeCorner(left, -move, _heights[i].left, raise, end));
                _corners.Add(MakeCorner(right, move, _heights[i].right, raise, end));
            }

            for (int i = 0; i < _corners.Count; i++)
            {
                for (int j = 0; j < i; j++)
                {
                    if (i / 2 != j / 2 && math.distance(_corners[i].game.xz, _corners[j].game.xz) <= kSamePlace) Join(i, j);
                }
            }
        }

        private static Corner MakeCorner(float3 corner, float3 move, HeightPlane plane, float raise, in End end)
        {
            float2 place = corner.xz + move.xz;
            plane.height = end.fixedHeight ? plane.height + corner.y - plane.At(place) : plane.height + raise;
            return new Corner { game = corner, move = move, place = place, plane = plane, change = plane.At(place) + move.y - corner.y, side = end.side };
        }

        /// <summary>Two corners in one place get one height, and where the one road runs on into the
        /// other also one place. A road end that is twisted or widened takes the other along; among
        /// two, and among two without, one whose height is fixed keeps it, and otherwise they meet
        /// in the middle.</summary>
        private void Join(int i, int j)
        {
            JoinSideways(i, j);
            bool fixedOne = _ends[i / 2].fixedHeight, fixedOther = _ends[j / 2].fixedHeight;
            bool twistedOne = _corners[i].move.y != 0f, twistedOther = _corners[j].move.y != 0f;
            if (fixedOne && fixedOther && !twistedOne && !twistedOther) return;
            float height = _corners[i].Height;
            float other = _corners[j].Height;
            float shared;
            if (twistedOne != twistedOther) shared = twistedOne ? height : other;
            else if (fixedOne != fixedOther) shared = fixedOne ? height : other;
            else shared = (height + other) * 0.5f;
            Lift(i, shared - height);
            Lift(j, shared - other);
        }

        private void Lift(int index, float by)
        {
            Corner corner = _corners[index];
            // A road end that is left to the game keeps the plane the game built it on.
            if (_ends[index / 2].fixedHeight) corner.move.y += by;
            else corner.plane.height += by;
            corner.change += by;
            _corners[index] = corner;
        }

        /// <summary>Writes the road end and its part of the junction's surface, and takes the paths
        /// at the side of the road along.</summary>
        private void Write(int index, bool all, ref Bounds3 nodeBounds)
        {
            End end = _ends[index];
            Corner left = _corners[index * 2];
            Corner right = _corners[index * 2 + 1];
            var composition = EntityManager.GetComponentData<Composition>(end.edge);

            var geometry = EntityManager.GetComponentData<EdgeGeometry>(end.edge);
            var before = geometry;
            bool moved;
            if (end.atStart)
            {
                moved = PutOn(left, end, ref geometry.m_Start.m_Left.a, ref geometry.m_Start.m_Left.b)
                        | PutOn(right, end, ref geometry.m_Start.m_Right.a, ref geometry.m_Start.m_Right.b);
                Measure(ref geometry.m_Start);
            }
            else
            {
                moved = PutOn(left, end, ref geometry.m_End.m_Right.d, ref geometry.m_End.m_Right.c)
                        | PutOn(right, end, ref geometry.m_End.m_Left.d, ref geometry.m_End.m_Left.c);
                Measure(ref geometry.m_End);
            }
            if (moved || !end.fixedHeight)
            {
                // It went along with the road end beside it.
                if (moved && !_game.ContainsKey(end.edge)) _game.Add(end.edge, before);
                WidenRoad(ref geometry, composition);
                EntityManager.SetComponentData(end.edge, geometry);
            }
            // Also beside a road end that stayed: the surface past it can move.
            MoveSidePaths(end.edge, GameGeometry(end.edge), before, geometry, all, end.atStart ? 0 : 1);

            var surface = SurfaceOf(end.edge, end.atStart);
            KeepSurface(end, surface);
            Shape(ref surface.m_Left.m_Left, index);
            Shape(ref surface.m_Left.m_Right, index);
            Shape(ref surface.m_Right.m_Left, index);
            Shape(ref surface.m_Right.m_Right, index);
            Shape(ref surface.m_Middle, index);
            WriteSurface(end, surface, composition, ref nodeBounds);
        }

        private void WidenRoad(ref EdgeGeometry geometry, in Composition composition)
        {
            Bounds3 bounds = MathUtils.TightBounds(geometry.m_Start.m_Left) | MathUtils.TightBounds(geometry.m_Start.m_Right)
                             | MathUtils.TightBounds(geometry.m_End.m_Left) | MathUtils.TightBounds(geometry.m_End.m_Right);
            Widen(ref geometry.m_Bounds, bounds, composition.m_Edge);
        }

        private EdgeNodeGeometry SurfaceOf(Entity edge, bool atStart)
            => atStart ? EntityManager.GetComponentData<StartNodeGeometry>(edge).m_Geometry : EntityManager.GetComponentData<EndNodeGeometry>(edge).m_Geometry;

        private void SetSurface(Entity edge, bool atStart, in EdgeNodeGeometry surface)
        {
            if (atStart) EntityManager.SetComponentData(edge, new StartNodeGeometry { m_Geometry = surface });
            else EntityManager.SetComponentData(edge, new EndNodeGeometry { m_Geometry = surface });
        }

        private void WriteSurface(in End end, EdgeNodeGeometry surface, in Composition composition, ref Bounds3 nodeBounds)
        {
            Measure(ref surface.m_Left);
            Measure(ref surface.m_Right);
            Bounds3 bounds = MathUtils.TightBounds(surface.m_Left.m_Left) | MathUtils.TightBounds(surface.m_Left.m_Right)
                             | MathUtils.TightBounds(surface.m_Right.m_Left) | MathUtils.TightBounds(surface.m_Right.m_Right)
                             | MathUtils.TightBounds(surface.m_Middle);
            Widen(ref surface.m_Bounds, bounds, end.atStart ? composition.m_StartNode : composition.m_EndNode);
            nodeBounds |= surface.m_Bounds;
            SetSurface(end.edge, end.atStart, surface);
        }

        /// <summary>One curve of the junction's surface. It begins on the line between the corners
        /// of its road end, with the slope the road has there, and ends inside the junction. The
        /// end of a road that is run up to the side of another keeps the height the game gave it
        /// against that side.</summary>
        private void Shape(ref Bezier4x3 curve, int index)
        {
            Corner left = _corners[index * 2];
            Corner right = _corners[index * 2 + 1];
            float2 across = right.game.xz - left.game.xz;
            float t = math.dot(curve.a.xz - left.game.xz, across) / math.max(kNearest, math.lengthsq(across));
            float change = left.side ? ChangeAt(curve.d.xz) : 0f;

            // To the side and up, by stretch and twist.
            float3 own = MoveOf(index, curve.a.xz);
            float3 atHandle = MoveAt(curve.c.xz);
            float3 atEnd = MoveAt(curve.d.xz);
            curve.a += own;
            curve.b += own;
            curve.c += atHandle;
            curve.d += atEnd;
            if (!_sloped) return;

            curve.a.y = math.lerp(left.plane.At(left.place), right.plane.At(right.place), t) + own.y;
            curve.b.y = math.lerp(left.plane.At(curve.b.xz), right.plane.At(curve.b.xz), t) + own.y;
            Shorten(curve.a, ref curve.b);
            if (left.side)
            {
                curve.c.y += change - atHandle.y;
                curve.d.y += change - atEnd.y;
                return;
            }
            curve.c.y = HeightAt(curve.c.xz) + atHandle.y;
            curve.d.y = HeightAt(curve.d.xz) + atEnd.y;
        }

        /// <summary>The surface inside the junction: the planes of all corners, the nearer the
        /// more. Where they are one plane, it is that plane.</summary>
        private float HeightAt(float2 place)
        {
            float sum = 0f, weights = 0f;
            for (int i = 0; i < _corners.Count; i++)
            {
                if (_corners[i].side) continue;
                float weight = 1f / math.max(kNearest, math.distancesq(place, _corners[i].place));
                sum += _corners[i].plane.At(place) * weight;
                weights += weight;
            }
            return weights > 0f ? sum / weights : _corners[0].plane.At(place);
        }

        /// <summary>How far up the corners around a place were moved.</summary>
        private float ChangeAt(float2 place)
        {
            float sum = 0f, weights = 0f;
            for (int i = 0; i < _corners.Count; i++)
            {
                if (_corners[i].side) continue;
                float weight = 1f / math.max(kNearest, math.distancesq(place, _corners[i].game.xz));
                sum += _corners[i].change * weight;
                weights += weight;
            }
            return weights > 0f ? sum / weights : 0f;
        }

        /// <summary>A path that ends at the junction runs up to the edge of its surface.</summary>
        private void FollowSurface(in End path, ref Bounds3 nodeBounds)
        {
            var surface = SurfaceOf(path.edge, path.atStart);
            KeepSurface(path, surface);
            Follow(ref surface.m_Left.m_Left, SurfaceMoveAt(surface.m_Left.m_Left.d.xz));
            Follow(ref surface.m_Left.m_Right, SurfaceMoveAt(surface.m_Left.m_Right.d.xz));
            Follow(ref surface.m_Right.m_Left, SurfaceMoveAt(surface.m_Right.m_Left.d.xz));
            Follow(ref surface.m_Right.m_Right, SurfaceMoveAt(surface.m_Right.m_Right.d.xz));
            Follow(ref surface.m_Middle, SurfaceMoveAt(surface.m_Middle.d.xz));
            WriteSurface(path, surface, EntityManager.GetComponentData<Composition>(path.edge), ref nodeBounds);
        }

        /// <summary>The paths that end at the side of a road run up to its edge, where the edge was
        /// when the game built them (GeometrySystem, FindTargetSegments): <paramref name="game"/>.
        /// Those built this frame move with it, from <paramref name="before"/> to
        /// <paramref name="now"/>; one built before that is on the edge as it is, and one beside a
        /// road that was not built is left to <see cref="MeetStandingRoads"/>. A path beside the
        /// very end of the road is on the junction's surface and moves with that: with the start
        /// or the end of the road as <paramref name="junction"/>, 0 or 1, or not yet with
        /// -1.</summary>
        private void MoveSidePaths(Entity road, in EdgeGeometry game, in EdgeGeometry before, in EdgeGeometry now, bool all, int junction)
        {
            if (!EntityManager.TryGetBuffer(road, true, out DynamicBuffer<ConnectedNode> nodes)) return;
            for (int i = 0; i < nodes.Length; i++)
            {
                Entity node = nodes[i].m_Node;
                if (!EntityManager.TryGetComponent(node, out NodeGeometry nodeGeometry)
                    || !EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> edges)) continue;
                bool moved = false;
                for (int j = 0; j < edges.Length; j++)
                {
                    Entity edge = edges[j].m_Edge;
                    if (!EntityManager.HasComponent<EdgeGeometry>(edge) || EntityManager.HasComponent<Deleted>(edge)
                        || !(all || EntityManager.HasComponent<Updated>(edge))) continue;
                    var ends = EntityManager.GetComponentData<Edge>(edge);
                    if ((ends.m_Start != node && ends.m_End != node) || !IsPath(edge)) continue;

                    var path = new End { edge = edge, atStart = ends.m_Start == node };
                    var surface = SurfaceOf(edge, path.atStart);
                    if (!IsNearestRoad(road, game, node, edges, surface.m_Left.m_Right.d.xz)) continue;
                    KeepSurface(path, surface);
                    Follow(ref surface.m_Left.m_Left, MoveBeside(game, before, now, surface.m_Left.m_Left.d.xz, junction));
                    Follow(ref surface.m_Left.m_Right, MoveBeside(game, before, now, surface.m_Left.m_Right.d.xz, junction));
                    Follow(ref surface.m_Right.m_Left, MoveBeside(game, before, now, surface.m_Right.m_Left.d.xz, junction));
                    Follow(ref surface.m_Right.m_Right, MoveBeside(game, before, now, surface.m_Right.m_Right.d.xz, junction));
                    Follow(ref surface.m_Middle, MoveBeside(game, before, now, surface.m_Middle.d.xz, junction));
                    WriteSurface(path, surface, EntityManager.GetComponentData<Composition>(edge), ref nodeGeometry.m_Bounds);
                    moved = true;
                }
                if (moved) EntityManager.SetComponentData(node, nodeGeometry);
            }
        }

        /// <summary>Where a path ends beside several roads, the game runs it up to the nearest
        /// one.</summary>
        private bool IsNearestRoad(Entity road, in EdgeGeometry geometry, Entity node, DynamicBuffer<ConnectedEdge> edges, float2 place)
        {
            float distance = DistanceTo(geometry, place, out _, out _, out _);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (edge == road || !EntityManager.HasComponent<EdgeGeometry>(edge)) continue;
                var ends = EntityManager.GetComponentData<Edge>(edge);
                if (ends.m_Start != node && ends.m_End != node && DistanceTo(GameGeometry(edge), place, out _, out _, out _) < distance) return false;
            }
            return true;
        }

        /// <summary>How far the edge of the road beside a place was moved; past the end of the
        /// road, how far the junction's surface was.</summary>
        private float3 MoveBeside(in EdgeGeometry game, in EdgeGeometry before, in EdgeGeometry now, float2 place, int junction)
        {
            DistanceTo(game, place, out bool inStart, out bool left, out float t);
            if (IsPastEnd(inStart, t))
            {
                if (junction == (inStart ? 0 : 1)) return SurfaceMoveAt(place);
                if (junction < 0) return default;
            }
            return MathUtils.Position(EdgeCurve(now, inStart, left), t) - MathUtils.Position(EdgeCurve(before, inStart, left), t);
        }

        private static bool IsPastEnd(bool inStart, float t) => inStart ? t < 0.001f : t > 0.999f;

        private static Bezier4x3 EdgeCurve(in EdgeGeometry geometry, bool inStart, bool left)
        {
            Segment segment = inStart ? geometry.m_Start : geometry.m_End;
            return left ? segment.m_Left : segment.m_Right;
        }

        /// <summary>How far a place is from the edges of a road, and which of the four curves is
        /// the nearest.</summary>
        private static float DistanceTo(in EdgeGeometry geometry, float2 place, out bool inStart, out bool left, out float t)
        {
            float nearest = float.MaxValue;
            inStart = left = false;
            t = 0f;
            for (int i = 0; i < 4; i++)
            {
                float distance = MathUtils.Distance(EdgeCurve(geometry, i < 2, i % 2 == 0).xz, place, out float at);
                if (distance >= nearest) continue;
                nearest = distance;
                inStart = i < 2;
                left = i % 2 == 0;
                t = at;
            }
            return nearest;
        }

        private static void Follow(ref Bezier4x3 curve, float3 move)
        {
            curve.c += move;
            curve.d += move;
        }

        /// <summary>Puts an edge of a road end on its corner and, unless the height is the game's,
        /// on its plane. Returns whether it was taken along by the road end beside it.</summary>
        private static bool PutOn(in Corner corner, in End end, ref float3 point, ref float3 handle)
        {
            float3 move = new float3(corner.place.x, corner.Height, corner.place.y) - point;
            if (!end.fixedHeight) move.y = 0f;
            bool moved = math.any(math.abs(move) > kMoved);
            if (moved)
            {
                point += move;
                handle += move;
            }
            if (end.fixedHeight) return moved;
            point.y = corner.plane.At(point.xz) + corner.move.y;
            handle.y = corner.plane.At(handle.xz) + corner.move.y;
            Shorten(point, ref handle);
            return moved;
        }

        /// <summary>A handle that rises too steeply gets shorter and keeps its direction, as in the
        /// first game (CalculateCorner_MainPatch).</summary>
        private static void Shorten(float3 point, ref float3 handle)
        {
            float rise = math.abs(handle.y - point.y);
            float most = JunctionHeights.kMaxHandleRise * math.distance(handle.xz, point.xz);
            if (rise > most) handle = math.lerp(point, handle, most / rise);
        }

        private static void Measure(ref Segment segment)
        {
            segment.m_Length.x = MathUtils.Length(segment.m_Left);
            segment.m_Length.y = MathUtils.Length(segment.m_Right);
        }

        private void Widen(ref Bounds3 bounds, Bounds3 curves, Entity composition)
        {
            Bounds1 height = EntityManager.TryGetComponent(composition, out NetCompositionData data) ? data.m_HeightRange : default;
            curves.min.y += height.min;
            curves.max.y += height.max;
            bounds |= curves;
        }
    }
}
