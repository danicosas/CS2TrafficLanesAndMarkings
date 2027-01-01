using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Utilities;
using Edge = Game.Net.Edge;
using Node = Game.Net.Node;
using SubLane = Game.Net.SubLane;
using SubObject = Game.Objects.SubObject;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.Dressing
{
    /// <summary>
    /// Puts up the streetlights the player chose for a road (<see cref="RoadDressing"/>) in place
    /// of those of its type.
    ///
    /// The game's SecondaryObjectSystem places the lights of a road, and of a junction, each time
    /// it rebuilds one: at the end of Modification4B there are new ones, and what is no longer
    /// wanted is tagged Deleted. This system runs first in Modification5, before any other system
    /// has seen those changes: it takes the new lights of a dressed road out again and puts its own
    /// up. They are the same kind of object the game places there (Secondary, owned by the road),
    /// so the game's own systems switch them with the daylight and the power supply
    /// (StreetLightSystem), list them, draw them, save them, and remove them with the road or, when
    /// the mod is gone, at its next rebuild. No game system is changed or switched off. The timing
    /// is that of Roadway Lighting Manager.
    ///
    /// The lights stand exactly the chosen distance apart. Roads of one type that simply continue
    /// and are dressed the same are one row: it runs through the points between them, where the
    /// game's lights go, and is centred between its two ends.
    ///
    /// At a junction, and where a road ends, the game's own places stay, with the model of the
    /// dressed road that has a light nearest to the junction. A road without lights, or with the
    /// model of its type, leaves the junction as the game has it.
    /// </summary>
    public partial class DressedLightSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private const int kMaxRow = 400;
        // Two lights of a junction nearer than this are one, as in SecondaryObjectSystem.
        private const float kSamePlace = 1f;
        // A light is where it should be when it is no further off than this.
        private const float kInPlace = 0.05f;
        private const float kSameTurn = 0.9999f;

        /// <summary>One road of a row.</summary>
        private sealed class Link
        {
            public Entity edge;
            /// <summary>It runs against the row.</summary>
            public bool flipped;
            public EdgeGeometry geometry;
            public Entity composition;
            public float width;
            /// <summary>Metres along the row where it starts and ends.</summary>
            public float from;
            public float to;
            /// <summary>Where a light can go across it, by side + 1.</summary>
            public readonly Spot[] spots = new Spot[3];
            /// <summary>Its type has no light of its own to put up, so it stays as the game has
            /// it.</summary>
            public bool noModel;
            public readonly List<Place> places = new List<Place>();
        }

        /// <summary>A place across a road and the light for it; without a model there is none.</summary>
        private struct Spot
        {
            public float2 place;
            public Entity model;
            public float arm;
        }

        private struct Place
        {
            public Entity prefab;
            /// <summary>Of a light along a road: which side of it, and metres from its start.</summary>
            public int side;
            public float distance;
            public Transform transform;
            /// <summary>It has no elevation, the game put it on the ground.</summary>
            public bool onGround;
            public Game.Objects.Elevation elevation;
        }

        private EntityQuery _dressedQuery;
        private EntityQuery _updatedRoadQuery;
        private EntityQuery _updatedNodeQuery;
        private EntityQuery _changedLightQuery;
        private StreetlightModels _models;

        // The lights that are not in the list of their road or junction yet.
        private readonly Dictionary<Entity, List<Entity>> _made = new Dictionary<Entity, List<Entity>>();
        private readonly List<Entity> _roads = new List<Entity>();
        private readonly List<Entity> _nodes = new List<Entity>();
        private readonly HashSet<Entity> _seen = new HashSet<Entity>();
        // The roads that were in a row already, and the points inside the rows.
        private readonly HashSet<Entity> _laid = new HashSet<Entity>();
        private readonly HashSet<Entity> _inside = new HashSet<Entity>();
        private readonly List<Link> _row = new List<Link>();
        private readonly List<Entity> _rowNodes = new List<Entity>();
        private readonly List<Entity> _poles = new List<Entity>();
        private readonly List<Entity> _roadPoles = new List<Entity>();
        private readonly List<Place> _places = new List<Place>();
        private readonly List<Place> _missing = new List<Place>();

        /// <summary>The installed streetlights.</summary>
        public StreetlightModels Models => _models;

        protected override void OnCreate()
        {
            base.OnCreate();
            _models = new StreetlightModels(EntityManager, World.GetOrCreateSystemManaged<PrefabSystem>(), GetEntityQuery(StreetlightModels.Query));
            _dressedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<RoadDressing>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _updatedRoadQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<RoadDressing>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _updatedNodeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            // The game places the lights of a road anew without tagging the road when its district
            // changes.
            _changedLightQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<StreetLight>(), ComponentType.ReadOnly<Secondary>(), ComponentType.ReadOnly<Owner>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            RequireForUpdate(_dressedQuery);
        }

        protected override void OnUpdate()
        {
            if (_updatedRoadQuery.IsEmptyIgnoreFilter && _updatedNodeQuery.IsEmptyIgnoreFilter && _changedLightQuery.IsEmptyIgnoreFilter) return;
            _made.Clear();
            _roads.Clear();
            _nodes.Clear();
            _seen.Clear();
            _laid.Clear();
            _inside.Clear();
            CollectChanged();
            for (int i = 0; i < _roads.Count; i++)
                if (!_laid.Contains(_roads[i])) LayRow(_roads[i]);
            for (int i = 0; i < _nodes.Count; i++)
                if (!_inside.Contains(_nodes[i])) MatchJunction(_nodes[i]);
        }

        // ----- what was rebuilt -------------------------------------------------------

        private void CollectChanged()
        {
            using (var lights = _changedLightQuery.ToEntityArray(Allocator.Temp))
            using (var owners = _changedLightQuery.ToComponentDataArray<Owner>(Allocator.Temp))
            {
                for (int i = 0; i < lights.Length; i++)
                {
                    Entity owner = owners[i].m_Owner;
                    if (!EntityManager.Exists(owner) || EntityManager.HasComponent<Deleted>(owner) || EntityManager.HasComponent<Temp>(owner)) continue;
                    if (EntityManager.HasComponent<Created>(lights[i]) && !EntityManager.HasComponent<Deleted>(lights[i])) AddMade(owner, lights[i]);
                    if (EntityManager.HasComponent<Edge>(owner)) AddRoad(owner);
                    else if (EntityManager.HasComponent<Node>(owner)) AddNode(owner);
                }
            }
            using (var roads = _updatedRoadQuery.ToEntityArray(Allocator.Temp))
                for (int i = 0; i < roads.Length; i++) AddRoad(roads[i]);
            using (var nodes = _updatedNodeQuery.ToEntityArray(Allocator.Temp))
                for (int i = 0; i < nodes.Length; i++) AddNode(nodes[i]);
        }

        private void AddMade(Entity owner, Entity light)
        {
            if (!_made.TryGetValue(owner, out List<Entity> lights)) _made.Add(owner, lights = new List<Entity>());
            lights.Add(light);
        }

        private bool IsDressed(Entity edge)
            => RoadDressingUtils.TryGet(EntityManager, edge, RoadDressingKind.Streetlights, out _) && !EntityManager.HasComponent<Deleted>(edge);

        private void AddRoad(Entity edge)
        {
            if (IsDressed(edge) && _seen.Add(edge)) _roads.Add(edge);
        }

        /// <summary>A junction with a dressed road, and those roads: what changed there can be
        /// where their rows end.</summary>
        private void AddNode(Entity node)
        {
            if (!EntityManager.HasBuffer<ConnectedEdge>(node) || !_seen.Add(node)) return;
            var connected = EntityManager.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            bool dressed = false;
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (!IsDressed(edge) || !RouteUtils.Touches(EntityManager, edge, node)) continue;
                dressed = true;
                AddRoad(edge);
            }
            if (dressed) _nodes.Add(node);
        }

        // ----- along a road -------------------------------------------------------------

        /// <summary>Puts up the lights of the row a road is in.</summary>
        private void LayRow(Entity seed)
        {
            if (!RoadDressingUtils.TryGet(EntityManager, seed, RoadDressingKind.Streetlights, out RoadDressing dressing)) return;
            _laid.Add(seed);
            if (RoadDressingUtils.GetRefusal(EntityManager, seed) != RoadDressingRefusal.None) return;
            Entity chosen = Entity.Null;
            if (dressing.HasModel && dressing.side != (byte)StreetlightSide.None)
            {
                chosen = _models.Find(dressing);
                if (chosen == Entity.Null)
                {
                    log.Debug($"road dressing: '{dressing.modelName}' is not installed, edge {seed.Index} keeps the lights of its type");
                    return;
                }
            }

            _row.Clear();
            _rowNodes.Clear();
            _row.Add(MakeLink(seed, false));
            var ends = EntityManager.GetComponentData<Edge>(seed);
            Extend(seed, ends.m_End, dressing, forward: true);
            Extend(seed, ends.m_Start, dressing, forward: false);
            // Always seen the same way, whichever of its roads was rebuilt: staggered lights would
            // change sides otherwise.
            if (_row[0].edge.Index > _row[_row.Count - 1].edge.Index)
            {
                _row.Reverse();
                for (int i = 0; i < _row.Count; i++) _row[i].flipped = !_row[i].flipped;
                dressing = RoadDressingUtils.Turned(dressing);
            }

            var side = (StreetlightSide)dressing.side;
            float total = 0f;
            for (int i = 0; i < _row.Count; i++)
            {
                Link link = _row[i];
                if (i > 0) total += math.distance(RowEnd(_row[i - 1], first: false), RowEnd(link, first: true));
                link.from = total;
                total += StreetlightPlaces.Length(link.geometry);
                link.to = total;
                FindSpots(link, side, chosen);
            }
            int count = side == StreetlightSide.None ? 0 : PlaceRow(side, math.clamp(dressing.spacing, RoadDressingUtils.kMinSpacing, RoadDressingUtils.kMaxSpacing), total);

            int made = 0;
            for (int i = 0; i < _row.Count; i++)
            {
                Link link = _row[i];
                // The tool does not offer it.
                if (link.noModel) continue;
                CollectPoles(link.edge, _poles);
                SetLit(link.edge, link.places.Count > 0 || HasOtherLights(link.edge));
                made += Replace(link.edge, link.places, _poles);
            }
            // The row runs through these points, so none of the game's lights there.
            for (int i = 0; i < _rowNodes.Count; i++)
            {
                CollectPoles(_rowNodes[i], _poles);
                for (int k = 0; k < _poles.Count; k++) RoadObjects.Remove(EntityManager, _poles[k]);
                SetLit(_rowNodes[i], count > 0 || HasOtherLights(_rowNodes[i]));
            }
            log.Debug($"road dressing: edge {seed.Index}: row of {_row.Count} roads, {total:0.#} m, {count} lights, {made} new");
        }

        private Link MakeLink(Entity edge, bool flipped)
        {
            Entity composition = EntityManager.GetComponentData<Composition>(edge).m_Edge;
            return new Link
            {
                edge = edge,
                flipped = flipped,
                geometry = EntityManager.GetComponentData<EdgeGeometry>(edge),
                composition = composition,
                width = EntityManager.GetComponentData<NetCompositionData>(composition).m_Width,
            };
        }

        /// <summary>Takes the roads the row goes on in beyond one of its ends into it.</summary>
        private void Extend(Entity edge, Entity node, RoadDressing dressing, bool forward)
        {
            bool flipped = false;
            while (_row.Count < kMaxRow)
            {
                Entity next = SpeedLimitUtils.Continuation(EntityManager, edge, node);
                if (next == Entity.Null || _laid.Contains(next)) return;
                // A roundabout keeps its lights, also one with two roads.
                if ((JunctionShapeUtils.NodeFlags(EntityManager, edge, EntityManager.GetComponentData<Edge>(edge).m_Start == node)
                     & CompositionFlags.General.Roundabout) != 0) return;
                if (!RoadDressingUtils.TryGet(EntityManager, next, RoadDressingKind.Streetlights, out RoadDressing other)
                    || RoadDressingUtils.GetRefusal(EntityManager, next) != RoadDressingRefusal.None) return;
                var from = EntityManager.GetComponentData<Edge>(edge);
                var to = EntityManager.GetComponentData<Edge>(next);
                bool sameWay = (from.m_End == node) == (to.m_Start == node);
                flipped ^= !sameWay;
                if (!dressing.Same(flipped ? RoadDressingUtils.Turned(other) : other)) return;

                _laid.Add(next);
                _inside.Add(node);
                _rowNodes.Add(node);
                if (forward) _row.Add(MakeLink(next, flipped));
                else _row.Insert(0, MakeLink(next, flipped));
                node = to.m_Start == node ? to.m_End : to.m_Start;
                edge = next;
            }
        }

        private static float3 RowEnd(Link link, bool first) => StreetlightPlaces.End(link.geometry, atStart: first != link.flipped);

        /// <summary>Works out where the lights of the row stand. Returns how many there are.</summary>
        private int PlaceRow(StreetlightSide side, float spacing, float total)
        {
            // Staggered, the lights of the two sides take turns.
            bool staggered = side == StreetlightSide.BothStaggered;
            float step = staggered ? spacing * 0.5f : spacing;
            // As the game counts them (SecondaryObjectSystem), but the distance is kept.
            int stations = (int)math.floor(total / step + 0.5f);
            if (stations == 0 && total > step * 0.1f) stations = 1;
            float first = (total - (stations - 1) * step) * 0.5f;

            int count = 0;
            int at = 0;
            for (int i = 0; i < stations; i++)
            {
                float along = first + i * step;
                while (at < _row.Count - 1 && along > (_row[at].to + _row[at + 1].from) * 0.5f) at++;
                Link link = _row[at];
                if (side == StreetlightSide.Median)
                {
                    count += Put(link, along, StreetlightPlaces.kMedian, spacing);
                    continue;
                }
                bool odd = (i & 1) != 0;
                if (side == StreetlightSide.Right || side == StreetlightSide.Both || (staggered && !odd)) count += Put(link, along, StreetlightPlaces.kRight, spacing);
                if (side == StreetlightSide.Left || side == StreetlightSide.Both || (staggered && odd)) count += Put(link, along, StreetlightPlaces.kLeft, spacing);
            }
            return count;
        }

        /// <summary>Adds one light to a road of the row. Returns 0 when there is no room for
        /// it.</summary>
        private int Put(Link link, float along, int rowSide, float spacing)
        {
            if (link.noModel) return 0;
            int side = link.flipped ? -rowSide : rowSide;
            Spot spot = link.spots[side + 1];
            if (spot.model == Entity.Null) return 0;
            float length = link.to - link.from;
            float distance = math.clamp(along - link.from, 0f, length);
            if (link.flipped) distance = length - distance;
            // One that belongs in the gap between two roads goes to the end of the nearer one, where
            // another may be already.
            for (int i = 0; i < link.places.Count; i++)
                if (link.places[i].side == side && math.abs(link.places[i].distance - distance) < spacing * 0.5f) return 0;
            Transform transform = StreetlightPlaces.At(link.geometry, link.width, distance, spot.place, side, spot.arm);
            if (IsOnSideConnection(link.edge, spot.model, transform.m_Position)) return 0;
            link.places.Add(new Place { prefab = spot.model, side = side, distance = distance, transform = transform, elevation = RoadObjects.ElevationOf(EntityManager, link.edge, link.composition, spot.place.y) });
            return 1;
        }

        /// <summary>Works out where lights go across a road of the row, and which: the chosen model,
        /// or else what its type has at each place. A median has other lights than the sides, with
        /// two arms.</summary>
        private void FindSpots(Link link, StreetlightSide rowSide, Entity chosen)
        {
            if (rowSide == StreetlightSide.None) return;
            if (chosen == Entity.Null) CollectPoles(link.edge, _poles);
            for (int side = StreetlightPlaces.kLeft; side <= StreetlightPlaces.kRight; side++)
            {
                if ((side == StreetlightPlaces.kMedian) != (rowSide == StreetlightSide.Median)) continue;
                if (!StreetlightPlaces.TryGetPlace(EntityManager, link.composition, side, out float2 place, out Entity light)) continue;
                Entity model = chosen != Entity.Null ? chosen : StreetlightModels.OfRoadType(EntityManager, link.composition, light, _poles);
                if (model == Entity.Null) link.noModel = true;
                else link.spots[side + 1] = new Spot { place = place, model = model, arm = StreetlightModels.ArmAngle(EntityManager, model) };
            }
        }

        /// <summary>Whether a light would stand in the way of a driveway or of the path to a
        /// building's door; the game leaves it out then (SecondaryObjectSystem.
        /// IsOnSideConnectionLane).</summary>
        private bool IsOnSideConnection(Entity edge, Entity prefab, float3 position)
        {
            if (!EntityManager.HasComponent<ObjectGeometryData>(prefab)) return false;
            var model = EntityManager.GetComponentData<ObjectGeometryData>(prefab);
            if ((model.m_Flags & Game.Objects.GeometryFlags.Physical) == 0
                || (model.m_Flags & (Game.Objects.GeometryFlags.WalkThrough | Game.Objects.GeometryFlags.IgnoreSecondaryCollision)) != 0) return false;
            float radius = math.cmax((model.m_Flags & Game.Objects.GeometryFlags.Standing) != 0 ? model.m_LegSize.xz : model.m_Size.xz) * 0.5f;

            var lanes = EntityManager.GetBuffer<SubLane>(edge, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if (!RoadObjects.IsSideConnection(EntityManager, lane)) continue;
                Entity lanePrefab = EntityManager.GetComponentData<PrefabRef>(lane).m_Prefab;
                if (!EntityManager.HasComponent<NetLaneData>(lanePrefab)) continue;
                float room = EntityManager.GetComponentData<NetLaneData>(lanePrefab).m_Width * 0.5f + radius + 0.5f;
                if (MathUtils.Distance(EntityManager.GetComponentData<Curve>(lane).m_Bezier.xz, position.xz, out _) < room) return true;
            }
            return false;
        }

        // ----- at a junction ------------------------------------------------------------

        /// <summary>Gives the lights of a junction the model of the dressed road.</summary>
        private void MatchJunction(Entity node)
        {
            Entity model = JunctionModel(node);
            if (model == Entity.Null) return;
            CollectPoles(node, _poles);
            float arm = StreetlightModels.ArmAngle(EntityManager, model);
            _places.Clear();
            for (int i = _poles.Count - 1; i >= 0; i--)
            {
                Entity prefab = EntityManager.GetComponentData<PrefabRef>(_poles[i]).m_Prefab;
                // The lamps of a path that ends here are not the road's.
                if (EntityManager.GetComponentData<StreetLightData>(prefab).m_Layer != StreetLightLayer.Default)
                {
                    _poles.RemoveAt(i);
                    continue;
                }
                var place = new Place { prefab = model, transform = EntityManager.GetComponentData<Transform>(_poles[i]) };
                if (EntityManager.HasComponent<Game.Objects.Elevation>(_poles[i])) place.elevation = EntityManager.GetComponentData<Game.Objects.Elevation>(_poles[i]);
                else place.onGround = true;
                // The arm of the new model goes where that of the old one was.
                if (prefab != model)
                    place.transform.m_Rotation = math.mul(place.transform.m_Rotation, quaternion.RotateY(StreetlightModels.ArmAngle(EntityManager, prefab) - arm));
                if (!HasPlaceAt(place.transform.m_Position)) _places.Add(place);
            }
            int made = Replace(node, _places, _poles);
            if (made > 0) log.Debug($"road dressing: node {node.Index}: {made} lights changed");
        }

        private bool HasPlaceAt(float3 position)
        {
            for (int i = 0; i < _places.Count; i++)
                if (math.distancesq(_places[i].transform.m_Position, position) < kSamePlace * kSamePlace) return true;
            return false;
        }

        /// <summary>The model the player chose for the road that has a light nearest to the
        /// junction, as Roadway Lighting Manager picks it. Entity.Null when none of its roads has
        /// one.</summary>
        private Entity JunctionModel(Entity node)
        {
            Entity best = Entity.Null;
            float nearest = float.MaxValue;
            float3 middle = EntityManager.GetComponentData<Node>(node).m_Position;
            var connected = EntityManager.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (!RoadDressingUtils.TryGet(EntityManager, edge, RoadDressingKind.Streetlights, out RoadDressing dressing)
                    || !dressing.HasModel || dressing.side == (byte)StreetlightSide.None
                    || !RouteUtils.Touches(EntityManager, edge, node)
                    || RoadDressingUtils.GetRefusal(EntityManager, edge) != RoadDressingRefusal.None) continue;
                Entity model = _models.Find(dressing);
                if (model == Entity.Null) continue;
                // A road too short for a light of its own still counts, after the others.
                float distance = float.MaxValue * 0.5f;
                CollectPoles(edge, _roadPoles);
                for (int k = 0; k < _roadPoles.Count; k++)
                    distance = math.min(distance, math.distancesq(middle, EntityManager.GetComponentData<Transform>(_roadPoles[k]).m_Position));
                if (distance > nearest || (distance == nearest && model.Index >= best.Index)) continue;
                nearest = distance;
                best = model;
            }
            return best;
        }

        // ----- the lights themselves ------------------------------------------------------

        /// <summary>Lists the streetlights of a road or junction that stand there now: those in its
        /// list and those made in this frame.</summary>
        private void CollectPoles(Entity owner, List<Entity> into)
        {
            into.Clear();
            if (EntityManager.HasBuffer<SubObject>(owner))
            {
                var objects = EntityManager.GetBuffer<SubObject>(owner, isReadOnly: true);
                for (int i = 0; i < objects.Length; i++)
                    if (IsPoleOf(owner, objects[i].m_SubObject)) into.Add(objects[i].m_SubObject);
            }
            if (!_made.TryGetValue(owner, out List<Entity> made)) return;
            for (int i = 0; i < made.Count; i++)
                if (IsPoleOf(owner, made[i]) && !into.Contains(made[i])) into.Add(made[i]);
        }

        /// <summary>Whether a light stays that is no streetlight alone, such as one on a pole with
        /// the wires of a tram line, or one of a line the player drew.</summary>
        private bool HasOtherLights(Entity owner)
        {
            if (EntityManager.HasBuffer<SubObject>(owner))
            {
                var objects = EntityManager.GetBuffer<SubObject>(owner, isReadOnly: true);
                for (int i = 0; i < objects.Length; i++)
                    if (IsOtherLight(objects[i].m_SubObject)) return true;
            }
            if (!_made.TryGetValue(owner, out List<Entity> made)) return false;
            for (int i = 0; i < made.Count; i++)
                if (IsOtherLight(made[i])) return true;
            return false;
        }

        private bool IsOtherLight(Entity light)
            => EntityManager.Exists(light) && EntityManager.HasComponent<StreetLight>(light) && !EntityManager.HasComponent<Deleted>(light)
               && (RoadObjects.IsOfLine(EntityManager, light) || !StreetlightModels.IsPole(EntityManager, EntityManager.GetComponentData<PrefabRef>(light).m_Prefab));

        private bool IsPoleOf(Entity owner, Entity light)
            => EntityManager.Exists(light) && EntityManager.HasComponent<StreetLight>(light) && EntityManager.HasComponent<Secondary>(light)
               && !EntityManager.HasComponent<Deleted>(light) && EntityManager.HasComponent<Owner>(light)
               // Not one of a line the player drew.
               && !RoadObjects.IsOfLine(EntityManager, light)
               && EntityManager.GetComponentData<Owner>(light).m_Owner == owner
               && StreetlightModels.IsPole(EntityManager, EntityManager.GetComponentData<PrefabRef>(light).m_Prefab);

        /// <summary>Leaves the <paramref name="poles"/> that are where they should be, removes the
        /// others and puts up what is missing. Returns how many that was.</summary>
        private int Replace(Entity owner, List<Place> places, List<Entity> poles)
        {
            _missing.Clear();
            for (int i = 0; i < places.Count; i++)
            {
                int at = FindInPlace(places[i], poles);
                if (at >= 0) poles.RemoveAt(at);
                else _missing.Add(places[i]);
            }
            for (int i = 0; i < poles.Count; i++) RoadObjects.Remove(EntityManager, poles[i]);
            for (int i = 0; i < _missing.Count; i++) Make(owner, _missing[i]);
            return _missing.Count;
        }

        private int FindInPlace(in Place place, List<Entity> poles)
        {
            for (int i = 0; i < poles.Count; i++)
            {
                if (EntityManager.GetComponentData<PrefabRef>(poles[i]).m_Prefab != place.prefab) continue;
                Transform transform = EntityManager.GetComponentData<Transform>(poles[i]);
                if (math.distancesq(transform.m_Position, place.transform.m_Position) < kInPlace * kInPlace
                    && math.abs(math.dot(transform.m_Rotation.value, place.transform.m_Rotation.value)) > kSameTurn) return i;
            }
            return -1;
        }

        /// <summary>Puts a light up, switched as the road's others.</summary>
        private void Make(Entity owner, in Place place)
        {
            Entity light = RoadObjects.Make(EntityManager, owner, place.prefab, place.transform, place.onGround ? (Game.Objects.Elevation?)null : place.elevation);
            var state = new StreetLight();
            if (EntityManager.HasComponent<Road>(owner)) StreetLightSystem.UpdateStreetLightState(ref state, EntityManager.GetComponentData<Road>(owner));
            EntityManager.SetComponentData(light, state);
            AddMade(owner, light);
        }

        private void SetLit(Entity owner, bool lit) => RoadObjects.SetLit(EntityManager, owner, lit);
    }
}
