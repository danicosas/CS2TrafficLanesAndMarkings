using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Systems.Prefabs;
using TrafficLanesMarkings.Utilities;
using Edge = Game.Net.Edge;
using Node = Game.Net.Node;
using SubLane = Game.Net.SubLane;
using SubObject = Game.Objects.SubObject;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.Dressing
{
    /// <summary>
    /// Puts up the objects of hand-drawn lines of props, trees, decals and networks
    /// (<see cref="MarkingStyle.Props"/> and the next ones): what stands where is worked out in
    /// <see cref="LineObjectPlaces"/>, from the line as it is drawn now.
    ///
    /// They are the same kind of object the game places along its own roads (Secondary, owned by the
    /// junction or road; a network is a lane with the mark of the painted lines), made by
    /// <see cref="RoadObjects"/> like the streetlights and guardrails of Road Dressing. So the road
    /// they stand on does not hide them, as it does objects the player puts there (OverrideSystem
    /// skips the owner of an object and the roads and junctions next to it), and they go with it. The
    /// game takes them all away each time it rebuilds the junction or road (Modification4B); that is
    /// the moment they are worked out again, also for a line that was changed, because that has its
    /// junction or road rebuilt. Those that are to stand where they stood are kept, the others are
    /// made or removed. Nothing is done while nothing is rebuilt.
    ///
    /// Before the other systems of Modification5 and after <see cref="DressedLightSystem"/>, which
    /// decides whether a road is lit, and the game's lists and the drawing see only the result. An
    /// object whose asset is not installed is left out; the line keeps its name.
    /// </summary>
    public partial class LineObjectSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // As many network pieces as one junction or road has path slots for.
        private const int kMostPieces = (MarkingSublanes.kEdgingSlotBase - MarkingSublanes.kLineObjectSlotBase) / 3;
        // Of one line whose decals repeat their picture, each time with a decal of its own.
        private const int kMostTiles = 4 * LineLooks.kMostObjects;

        /// <summary>An object or a lane that is to stand there.</summary>
        private struct Item
        {
            public Entity prefab;
            public int hash;
            public Transform transform;
            /// <summary>Above the road or junction.</summary>
            public float height;
            public int colourChoice;
            public int colour;

            // Of a network lane.
            public bool isLane;
            /// <summary>Which of the path slots for these lanes it has.</summary>
            public int slot;
            public Bezier4x3 curve;
            public float widthOffset;
        }

        /// <summary>The visible parts of a line that lie end to end and have the same style.</summary>
        private struct Run
        {
            public int line;
            public int style;
            public float2 range;
        }

        private EntityQuery _owners;
        private EntityQuery _updatedOwners;
        private EntityQuery _removed;
        private EntityQuery _removedCarriers;
        private EntityQuery _newParts;
        private EntityQuery _models;
        private EntityQuery _networkModels;
        private LineObjectModels _props;
        private LineObjectModels _trees;
        private LineObjectModels _decals;
        private EdgingModels _networks;
        private ScaledModelSystem _scaledModels;
        private PillarRebuildSystem _parts;
        private ComponentLookup<NetPieceData> _pieces;
        private bool _loaded;
        // Whether the owner that is worked on has a lamp on one of its lines.
        private bool _hasLamp;

        private readonly HashSet<Entity> _work = new HashSet<Entity>();
        // Those that wait for the geometry of a road or for a prefab.
        private readonly HashSet<Entity> _pending = new HashSet<Entity>();
        private readonly List<Run> _runs = new List<Run>();
        private readonly List<LineObjectPlace> _places = new List<LineObjectPlace>();
        private readonly List<Bezier4x3> _curves = new List<Bezier4x3>();
        private readonly List<float2> _raises = new List<float2>();
        private readonly List<Item> _items = new List<Item>();
        private readonly List<Entity> _standing = new List<Entity>();
        private readonly Dictionary<int, Entity> _byHash = new Dictionary<int, Entity>();
        private readonly List<Entity> _children = new List<Entity>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _scaledModels = World.GetOrCreateSystemManaged<ScaledModelSystem>();
            _parts = World.GetOrCreateSystemManaged<PillarRebuildSystem>();
            _pieces = GetComponentLookup<NetPieceData>(isReadOnly: true);
            var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            _models = GetEntityQuery(LineObjectModels.Query);
            _networkModels = GetEntityQuery(EdgingModels.Query);
            _props = new LineObjectModels(EntityManager, prefabs, _models, MarkingStyle.Props);
            _trees = new LineObjectModels(EntityManager, prefabs, _models, MarkingStyle.Trees);
            _decals = new LineObjectModels(EntityManager, prefabs, _models, MarkingStyle.Decals);
            // Kerbs count too, which are lower than what stands along a road.
            _networks = new EdgingModels(EntityManager, prefabs, _networkModels, GetEntityQuery(EdgingModels.FenceQuery), minHeight: 0f);

            var ownerTypes = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Edge>() };
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _owners = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<MarkingLine>(), ComponentType.ReadOnly<MarkingSegment>(), ComponentType.ReadOnly<SubObject>(), ComponentType.ReadOnly<SubLane>() },
                Any = ownerTypes,
                None = notTempDeleted,
            });
            _updatedOwners = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<MarkingLine>(), ComponentType.ReadOnly<MarkingSegment>(), ComponentType.ReadOnly<SubObject>(),
                    ComponentType.ReadOnly<SubLane>(), ComponentType.ReadOnly<Updated>(),
                },
                Any = ownerTypes,
                None = notTempDeleted,
            });
            // The game also takes the objects of a road away without tagging the road, when its
            // district changes.
            _removed = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<LineObject>(), ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            _removedCarriers = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<LineObject>(), ComponentType.ReadOnly<SubObject>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            _newParts = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Objects.Object>(), ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Created>() },
                None = new[] { ComponentType.ReadOnly<LineObject>(), ComponentType.ReadOnly<Secondary>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        protected override void OnGameLoaded(Colossal.Serialization.Entities.Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            // Entities of the city before.
            _pending.Clear();
            _loaded = true;
        }

        /// <summary>Changes when objects are installed or removed.</summary>
        public int ModelCount => _models.CalculateEntityCount() + _networkModels.CalculateEntityCount();

        /// <summary>The objects a line of this style can have, by name.</summary>
        public List<RoadTypeChoice> CollectModels(MarkingStyle style) => style switch
        {
            MarkingStyle.Props => _props.Collect(),
            MarkingStyle.Trees => _trees.Collect(),
            MarkingStyle.Decals => _decals.Collect(),
            MarkingStyle.Network => _networks.Collect(),
            _ => new List<RoadTypeChoice>(),
        };

        /// <summary>The name of a model as <see cref="LineLooks.ModelText"/> writes it.</summary>
        public string NameOf(Entity model)
        {
            var named = new RoadDressing();
            _props.Name(ref named, model);
            return LineLooks.ModelText(named.modelType.ToString(), named.modelName.ToString());
        }

        private Entity FindModel(int style, in MarkingLineLook look)
        {
            var named = new RoadDressing { modelType = look.modelType, modelName = look.modelName };
            switch ((MarkingStyle)style)
            {
                case MarkingStyle.Props: return _props.Find(named);
                case MarkingStyle.Trees: return _trees.Find(named);
                case MarkingStyle.Decals: return _decals.Find(named);
                default: return _networks.Find(named);
            }
        }

        protected override void OnUpdate()
        {
            if (_scaledModels.HasCopies && !_newParts.IsEmptyIgnoreFilter) SizeParts();
            _work.Clear();
            if (_loaded)
            {
                _loaded = false;
                Queue(_owners);
            }
            if (!_updatedOwners.IsEmptyIgnoreFilter) Queue(_updatedOwners);
            if (!_removed.IsEmptyIgnoreFilter)
            {
                using var owners = _removed.ToComponentDataArray<Owner>(Allocator.Temp);
                for (int i = 0; i < owners.Length; i++) _work.Add(owners[i].m_Owner);
            }
            _work.UnionWith(_pending);
            _pending.Clear();
            if (_work.Count > 0)
            {
                _pieces.Update(this);
                foreach (Entity owner in _work)
                    if (IsOwner(owner) && !Lay(owner)) _pending.Add(owner);
            }
            RemoveParts();
        }

        private void Queue(EntityQuery owners)
        {
            using var entities = owners.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++) _work.Add(entities[i]);
        }

        private bool IsOwner(Entity owner)
            => EntityManager.Exists(owner) && !EntityManager.HasComponent<Deleted>(owner) && !EntityManager.HasComponent<Temp>(owner)
               && EntityManager.HasBuffer<MarkingLine>(owner) && EntityManager.HasBuffer<MarkingSegment>(owner)
               && EntityManager.HasBuffer<SubObject>(owner) && EntityManager.HasBuffer<SubLane>(owner);

        /// <summary>Puts up what the lines of a junction or road are to have and removes the rest.
        /// False when something is not there yet: it is done in a later frame then.</summary>
        private bool Lay(Entity owner)
        {
            _items.Clear();
            _hasLamp = false;
            CollectRuns(owner);
            if (_runs.Count > 0 && !CollectItems(owner)) return false;
            CollectStanding(owner);
            if (_items.Count == 0 && _standing.Count == 0) return true;

            int kept = 0, made = 0;
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                if (!_byHash.TryGetValue(_items[i].hash, out Entity standing)) continue;
                _byHash.Remove(_items[i].hash);
                _standing.Remove(standing);
                // The game took it away in this frame with all others; that is how it keeps its own.
                if (EntityManager.HasComponent<Deleted>(standing)) EntityManager.RemoveComponent<Deleted>(standing);
                _items.RemoveAt(i);
                kept++;
            }
            for (int i = 0; i < _standing.Count; i++)
                if (!EntityManager.HasComponent<Deleted>(_standing[i])) RoadObjects.Remove(EntityManager, _standing[i]);
            if (_items.Count > 0)
            {
                Entity composition = CompositionAt(owner);
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i].isLane) MakeLane(owner, _items[i]);
                    else MakeObject(owner, composition, _items[i]);
                    made++;
                }
            }
            // One that is lit by itself stays as it is: in a tunnel the lights are on by day too.
            if (_hasLamp && EntityManager.HasComponent<Road>(owner) && (EntityManager.GetComponentData<Road>(owner).m_Flags & Game.Net.RoadFlags.IsLit) == 0)
                RoadObjects.SetLit(EntityManager, owner, lit: true);
            if (made > 0 || _standing.Count > 0) log.Debug($"line objects: #{owner.Index}: {kept} kept, {made} new, {_standing.Count} gone");
            return true;
        }

        // ----- what is to stand there -------------------------------------------------

        private void CollectRuns(Entity owner)
        {
            _runs.Clear();
            var lines = EntityManager.GetBuffer<MarkingLine>(owner, isReadOnly: true);
            var parts = EntityManager.GetBuffer<MarkingSegment>(owner, isReadOnly: true);
            for (int i = 0; i < parts.Length; i++)
            {
                MarkingSegment part = parts[i];
                if (!part.visible || part.lineIndex < 0 || part.lineIndex >= lines.Length || !((MarkingStyle)part.style).IsObjects()) continue;
                if (!lines[part.lineIndex].look.HasModel) continue;
                int last = _runs.Count - 1;
                // Cut in two by a line that crosses it: that is nothing to the objects.
                if (last >= 0 && _runs[last].line == part.lineIndex && _runs[last].style == part.style && math.abs(_runs[last].range.y - part.tStart) < 1e-4f)
                {
                    Run longer = _runs[last];
                    longer.range.y = part.tEnd;
                    _runs[last] = longer;
                }
                else _runs.Add(new Run { line = part.lineIndex, style = part.style, range = new float2(part.tStart, part.tEnd) });
            }
        }

        /// <summary>False when a road has no geometry or a model of another size is not made
        /// yet.</summary>
        private bool CollectItems(Entity owner)
        {
            using var lines = EntityManager.GetBuffer<MarkingLine>(owner, isReadOnly: true).ToNativeArray(Allocator.Temp);
            var dots = MarkingEndpointExtractor.Extract(EntityManager, owner);
            bool complete = true;
            int pieces = 0;
            for (int r = 0; r < _runs.Count; r++)
            {
                Run run = _runs[r];
                MarkingLine line = lines[run.line];
                if (!MarkingCurveBuilder.TryBuild(dots, line, out Bezier4x3 full))
                {
                    complete &= !MarkingEndpointExtractor.IsEdgeAliveButUnready(EntityManager, line.sourceEdge)
                                && !MarkingEndpointExtractor.IsEdgeAliveButUnready(EntityManager, line.targetEdge);
                    continue;
                }
                Entity model = FindModel(run.style, line.look);
                if (model == Entity.Null)
                {
                    log.Debug($"line objects: '{line.look.modelName}' is not installed, line {run.line} of #{owner.Index} has nothing");
                    continue;
                }
                // How high the surface lies above the line at its two ends.
                var surface = new float2(SurfaceAt(line.sourceEdge, full.a) - full.a.y, SurfaceAt(line.targetEdge, full.d) - full.d.y);
                Bezier4x3 path = MathUtils.Cut(full, run.range);
                surface = surface.x + (surface.y - surface.x) * run.range;
                if (run.style == (int)MarkingStyle.Network) AddNetwork(owner, model, line.look, path, surface, ref pieces);
                else complete &= AddObjects(owner, model, run, line, path, surface);
            }
            return complete;
        }

        /// <summary>The surface of a road at a place, or the height of the place where the road has
        /// none.</summary>
        private float SurfaceAt(Entity road, float3 position)
        {
            if (!EntityManager.HasComponent<EdgeGeometry>(road) || !EntityManager.HasComponent<Composition>(road)) return position.y;
            Entity composition = EntityManager.GetComponentData<Composition>(road).m_Edge;
            if (!EntityManager.HasComponent<NetCompositionData>(composition) || !EntityManager.HasBuffer<NetCompositionPiece>(composition)) return position.y;
            return NetUtils.TryGetSurfaceHeight(EntityManager.GetComponentData<EdgeGeometry>(road), EntityManager.GetComponentData<NetCompositionData>(composition),
                EntityManager.GetBuffer<NetCompositionPiece>(composition, isReadOnly: true), ref _pieces, position, out float height) ? height : position.y;
        }

        /// <summary>The same beside the line: on a road the surface there, a sidewalk for example. A
        /// junction has no such measure, so the height follows that of the line.</summary>
        private float SurfaceBeside(Entity owner, float3 position, float ofLine)
        {
            float line = position.y + ofLine;
            if (!EntityManager.HasComponent<Edge>(owner)) return line;
            float there = SurfaceAt(owner, position);
            return there == position.y ? line : there;
        }

        private bool AddObjects(Entity owner, Entity model, in Run run, in MarkingLine line, Bezier4x3 path, float2 surface)
        {
            var seed = Fnv1a.Create();
            seed.Add(line.sourceGapIndex);
            seed.Add(line.targetGapIndex);
            seed.Add(run.range.x);
            seed.Add(line.look.modelName.GetHashCode());
            Bounds3 bounds = EntityManager.GetComponentData<ObjectGeometryData>(model).m_Bounds;
            float3 own = MathUtils.Size(bounds);
            _places.Clear();
            LineObjectPlaces.Collect(path, run.style, line.look, own.z, (uint)seed.Value32, _places);

            bool ready = true;
            bool isDecal = run.style == (int)MarkingStyle.Decals;
            bool isTree = EntityManager.HasComponent<PlantData>(model);
            int choice = isTree ? 0 : LineLooks.Value(run.style, line.look, LineSetting.ColourChoice);
            int colour = choice < 0 ? LineLooks.Value(run.style, line.look, LineSetting.Colour) : 0;
            MarkingLineLook wear = isDecal ? LineLooks.WearOf(run.style, line.look) : default;
            // Of a decal that shows its picture several times each is a decal of its own.
            float3 decal = isDecal ? DecalScale(run.style, line.look, own) : 1f;
            float2 tiles = isDecal
                ? new float2(LineLooks.Value(run.style, line.look, LineSetting.DecalTilesAcross), LineLooks.Value(run.style, line.look, LineSetting.DecalTilesAlong)) * 0.01f
                : 1f;
            var count = (int2)math.ceil(tiles - 0.001f);
            float3 tile = decal / new float3(tiles.x, 1f, tiles.y);
            int most = _places.Count;
            if (most * count.x * count.y > kMostTiles)
            {
                most = kMostTiles / (count.x * count.y);
                log.Warn($"line objects: #{owner.Index}: line {run.line} has more than {kMostTiles} decals, the rest is left out");
            }
            for (int i = 0; i < most; i++)
            {
                LineObjectPlace place = _places[i];
                float share = _places.Count > 1 ? i / (_places.Count - 1f) : 0.5f;
                float3 position = place.position;
                float height = SurfaceBeside(owner, position, math.lerp(surface.x, surface.y, share)) - position.y + place.raise;
                position.y += height;
                for (int k = 0; k < count.x * count.y; k++)
                {
                    var at = new float2(k % count.x, k / count.x);
                    // The last one of a broken number shows a part of the picture.
                    float2 part = math.min(1f, tiles - at);
                    float3 scale = isDecal ? tile * new float3(part.x, 1f, part.y) : place.size * 0.01f;
                    if (!_scaledModels.TryGet(model, scale, part, wear, out Entity prefab))
                    {
                        ready = false;
                        continue;
                    }
                    if (prefab == Entity.Null) continue;
                    // From the middle of the whole decal to that of this one, and the picture need not lie
                    // in the middle of its model.
                    float2 offset = ((at + 0.5f * part) - 0.5f * tiles) * own.xz * tile.xz + MathUtils.Center(bounds).xz * (decal.xz - tile.xz * part);
                    if (!isDecal) offset = 0f;
                    var item = new Item
                    {
                        prefab = prefab,
                        transform = new Transform(position + math.rotate(place.rotation, new float3(offset.x, 0f, offset.y)), place.rotation),
                        height = height,
                        colourChoice = choice,
                        colour = colour,
                    };
                    item.hash = HashOf(item);
                    _items.Add(item);
                    _hasLamp |= EntityManager.HasComponent<StreetLightData>(prefab);
                }
            }
            return ready;
        }

        /// <summary>How many times larger than its own size a decal is to be; one without a size of
        /// the player's has its own.</summary>
        private static float3 DecalScale(int style, in MarkingLineLook look, float3 own)
        {
            var wanted = new float3(LineLooks.Value(style, look, LineSetting.DecalWidth), LineLooks.Value(style, look, LineSetting.DecalHeight),
                LineLooks.Value(style, look, LineSetting.DecalLength)) * 0.01f;
            return math.select(wanted / math.max(own, 0.01f), 1f, wanted == 0f);
        }

        private void AddNetwork(Entity owner, Entity model, in MarkingLineLook look, Bezier4x3 path, float2 surface, ref int pieces)
        {
            const int style = (int)MarkingStyle.Network;
            _curves.Clear();
            _raises.Clear();
            LineObjectPlaces.CollectNetwork(path, look, _curves, _raises);
            int choice = LineLooks.Value(style, look, LineSetting.ColourChoice);
            float width = EntityManager.GetComponentData<NetLaneData>(model).m_Width;
            bool flipped = LineLooks.Value(style, look, LineSetting.Flip) != 0;
            for (int i = 0; i < _curves.Count; i++)
            {
                if (pieces >= kMostPieces)
                {
                    log.Warn($"line objects: #{owner.Index}: more than {kMostPieces} pieces of networks, the rest is left out");
                    return;
                }
                Bezier4x3 curve = _curves[i];
                float2 share = new float2(i, i + 1) / _curves.Count;
                if (flipped) share = 1f - share;
                float start = SurfaceBeside(owner, curve.a, math.lerp(surface.x, surface.y, share.x)) - curve.a.y + _raises[i].x;
                float end = SurfaceBeside(owner, curve.d, math.lerp(surface.x, surface.y, share.y)) - curve.d.y + _raises[i].y;
                curve.a.y += start;
                curve.b.y += math.lerp(start, end, 1f / 3f);
                curve.c.y += math.lerp(start, end, 2f / 3f);
                curve.d.y += end;
                var item = new Item
                {
                    prefab = model,
                    isLane = true,
                    slot = pieces++,
                    curve = curve,
                    widthOffset = width * (LineLooks.Value(style, look, LineSetting.NetWidth) * 0.01f - 1f),
                    colourChoice = choice,
                    colour = choice < 0 ? LineLooks.Value(style, look, LineSetting.Colour) : 0,
                };
                item.hash = HashOf(item);
                _items.Add(item);
            }
        }

        private static int HashOf(in Item item)
        {
            var h = Fnv1a.Create();
            h.Add(item.prefab);
            h.Add(item.colourChoice);
            h.Add(item.colour);
            if (item.isLane)
            {
                h.Add(item.slot);
                h.Add(math.hash(new float4x3(new float4(item.curve.a, item.widthOffset), new float4(item.curve.b, 0f), new float4(item.curve.c, 0f))));
                h.Add(math.hash(item.curve.d));
            }
            else
            {
                h.Add(math.hash(item.transform.m_Position));
                h.Add(math.hash(item.transform.m_Rotation));
                h.Add(item.height);
            }
            return h.Value32;
        }

        // ----- what stands there --------------------------------------------------------

        /// <summary>Lists the objects and lanes of the owner's lines, those the game took away in this
        /// frame included.</summary>
        private void CollectStanding(Entity owner)
        {
            _standing.Clear();
            _byHash.Clear();
            var objects = EntityManager.GetBuffer<SubObject>(owner, isReadOnly: true);
            for (int i = 0; i < objects.Length; i++)
                if (IsOurs(owner, objects[i].m_SubObject)) _standing.Add(objects[i].m_SubObject);
            var lanes = EntityManager.GetBuffer<SubLane>(owner, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
                if (IsOurs(owner, lanes[i].m_SubLane)) _standing.Add(lanes[i].m_SubLane);

            for (int i = _standing.Count - 1; i >= 0; i--)
            {
                Entity entity = _standing[i];
                LineObject mark = EntityManager.GetComponentData<LineObject>(entity);
                if (!RoadObjects.IsOfLine(EntityManager, entity))
                {
                    // The game moved it to where it wanted a sign or light of this model: it is that now.
                    // One that Road Dressing has removed since keeps the mark, for what stands on it.
                    if (!EntityManager.HasComponent<Deleted>(entity)) EntityManager.RemoveComponent<LineObject>(entity);
                    _standing.RemoveAt(i);
                    continue;
                }
                if (!_byHash.ContainsKey(mark.hash)) _byHash.Add(mark.hash, entity);
            }
        }

        private bool IsOurs(Entity owner, Entity entity)
            => EntityManager.Exists(entity) && EntityManager.HasComponent<LineObject>(entity) && EntityManager.HasComponent<Owner>(entity)
               && EntityManager.GetComponentData<Owner>(entity).m_Owner == owner;

        // ----- the objects themselves ---------------------------------------------------

        /// <summary>The composition of the road, or for a junction that of its first road.</summary>
        private Entity CompositionAt(Entity owner)
        {
            Entity road = owner;
            if (EntityManager.HasBuffer<ConnectedEdge>(owner))
            {
                var roads = EntityManager.GetBuffer<ConnectedEdge>(owner, isReadOnly: true);
                road = roads.Length > 0 ? roads[0].m_Edge : Entity.Null;
            }
            if (road == Entity.Null || !EntityManager.HasComponent<Composition>(road)) return Entity.Null;
            Entity composition = EntityManager.GetComponentData<Composition>(road).m_Edge;
            return EntityManager.HasComponent<NetCompositionData>(composition) ? composition : Entity.Null;
        }

        private void MakeObject(Entity owner, Entity composition, in Item item)
        {
            Game.Objects.Elevation? elevation = composition == Entity.Null
                ? (Game.Objects.Elevation?)null
                : RoadObjects.ElevationOf(EntityManager, owner, composition, item.height);
            Entity made = RoadObjects.Make(EntityManager, owner, item.prefab, item.transform, elevation);
            EntityManager.AddComponentData(made, new LineObject { hash = item.hash, place = item.transform });
            // Without a size of its own a tree is grown up, in the size its model has.
            if (!ScaledModelSystem.SetSize(EntityManager, made, item.prefab) && EntityManager.HasComponent<Tree>(made))
                EntityManager.SetComponentData(made, new Tree { m_State = TreeState.Adult, m_Growth = 128 });
            // The game's mark for trees that stay as they are.
            if (EntityManager.HasComponent<Decoration>(made)) EntityManager.SetComponentEnabled<Decoration>(made, true);
            if (EntityManager.HasComponent<StreetLight>(made) && EntityManager.HasComponent<Road>(owner))
            {
                var state = new StreetLight();
                StreetLightSystem.UpdateStreetLightState(ref state, EntityManager.GetComponentData<Road>(owner));
                EntityManager.SetComponentData(made, state);
            }
            Colour(made, item);
            if (EntityManager.HasBuffer<Game.Prefabs.SubObject>(item.prefab)) _parts.Complete(made);
        }

        private void MakeLane(Entity owner, in Item item)
        {
            Entity made = RoadObjects.MakeLane(EntityManager, owner, item.prefab, item.curve, MarkingSublanes.kLineObjectSlotBase + item.slot * 3);
            EntityManager.AddComponentData(made, new LineObject { hash = item.hash });
            if (item.widthOffset != 0f)
            {
                // As the game draws a lane that gets wider or narrower in a junction.
                var width = new NodeLane { m_WidthOffset = item.widthOffset };
                if (EntityManager.HasComponent<NodeLane>(made)) EntityManager.SetComponentData(made, width);
                else EntityManager.AddComponentData(made, width);
            }
            Colour(made, item);
        }

        private void Colour(Entity made, in Item item)
        {
            if (!EntityManager.HasBuffer<MeshColor>(made)) return;
            if (item.colourChoice > 0)
            {
                EntityManager.AddComponentData(made, new MeshColorVariation((byte)item.colourChoice));
                return;
            }
            if (!EntityManager.HasBuffer<CustomMeshColor>(made)) return;
            LineObjectModels.ColoursOf(EntityManager, item.prefab, out bool ownColour);
            bool isOwn = item.colourChoice < 0 && ownColour;
            if (isOwn)
            {
                uint rgba = unchecked((uint)item.colour);
                var colour = new UnityEngine.Color((rgba >> 24) / 255f, ((rgba >> 16) & 0xFF) / 255f, ((rgba >> 8) & 0xFF) / 255f, (rgba & 0xFF) / 255f);
                var colours = EntityManager.GetBuffer<CustomMeshColor>(made);
                colours.Clear();
                colours.Add(new CustomMeshColor { m_ColorSet = new ColorSet(colour) });
            }
            EntityManager.SetComponentEnabled<CustomMeshColor>(made, isOwn);
        }

        /// <summary>What the game has just put on an object of another size gets that size too.</summary>
        private void SizeParts()
        {
            using var parts = _newParts.ToEntityArray(Allocator.Temp);
            using var prefabs = _newParts.ToComponentDataArray<PrefabRef>(Allocator.Temp);
            for (int i = 0; i < parts.Length; i++)
                if (EntityManager.HasComponent<ScaledModel>(prefabs[i].m_Prefab)) ScaledModelSystem.SetSize(EntityManager, parts[i], prefabs[i].m_Prefab);
        }

        /// <summary>What stood on the objects that are gone, a lamp for example: the game does not take
        /// that away with them.</summary>
        private void RemoveParts()
        {
            if (_removedCarriers.IsEmptyIgnoreFilter) return;
            _children.Clear();
            using (var carriers = _removedCarriers.ToEntityArray(Allocator.Temp))
                for (int i = 0; i < carriers.Length; i++) RoadObjects.CollectChildren(EntityManager, carriers[i], _children);
            for (int i = 0; i < _children.Count; i++) RoadObjects.Remove(EntityManager, _children[i]);
        }
    }
}
