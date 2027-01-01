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
using Unity.Jobs;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Utilities;
using Edge = Game.Net.Edge;
using Node = Game.Net.Node;
using Elevation = Game.Objects.Elevation;
using Stack = Game.Objects.Stack;
using SubObject = Game.Objects.SubObject;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.Dressing
{
    /// <summary>
    /// Carries out what the player changed about single bridge pillars (<see cref="RoadDressing"/>
    /// of the kind Pillar): deletes them, moves them along or across the deck, or puts another model
    /// in their place.
    ///
    /// The game puts up all pillars of a road, and of a node, each time it rebuilds one
    /// (SubObjectSystem in Modification2B; AlignSystem in Modification4 then fits them below the
    /// deck). It knows nothing of the changes, so it brings a deleted pillar back, sets a moved one
    /// where it belongs, and replaces another model. The changes are made again right after that,
    /// first in Modification5, before the systems that list and draw objects have seen the pillars:
    /// Better Bulldozer keeps removed parts of a road removed in the same way
    /// (RemoveRegeneratedSubelementPrefabsSystem). No game system is changed or switched off. The
    /// pillars stay ordinary parts of the road, saved with it.
    ///
    /// The game does not know a pillar by a name, so an entry holds where the game puts its pillar.
    /// After a rebuild the pillar at that place is the one, or when there is none, as after the road
    /// was moved, the one with the same number (Aligned); the entry takes its new place over. The
    /// place comes first, because the game numbers evenly spaced pillars from the start of the road,
    /// which is at the other end after a flip. When the road or node itself is gone, by a split, a
    /// join or another road type, the entry goes to the pillar the game has put up at the same place,
    /// whatever that belongs to. One that has none there any more is dropped, and counted when a road
    /// is still there or a tool of TLM's moved or replaced the old one.
    /// </summary>
    public partial class DressedPillarSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // After a rebuild, a pillar this near is still the same one. Metres.
        private const float kNear = 3f;
        // A pillar of another road or node that has taken over this one's place. Metres.
        private const float kTakenOver = 2f;
        // A road still runs where a pillar was when it comes this near.
        private const float kOnRoad = 3f;
        // A pillar that was not put up anew is no further from its place in the game than this.
        private const float kAtRest = 0.5f;
        // Water this deep counts as the ground of a pillar, as in AlignSystem.
        private const float kWaterDepth = 0.2f;

        private PillarRebuildSystem _rebuilds;
        private SegmentRuleSystem _segmentRules;
        private TerrainSystem _terrainSystem;
        private WaterSystem _waterSystem;
        private PillarModels _models;
        private EntityQuery _changedQuery;
        private EntityQuery _updatedPillarQuery;
        private EntityQuery _createdRoadQuery;

        private readonly List<Entity> _pillars = new List<Entity>();
        private readonly HashSet<Entity> _done = new HashSet<Entity>();
        private readonly List<Entity> _children = new List<Entity>();
        private TerrainHeightData _terrain;
        private WaterSurfaceData<SurfaceWater> _water;
        private bool _hasGround;

        /// <summary>The installed pillars.</summary>
        public PillarModels Models => _models;

        protected override void OnCreate()
        {
            base.OnCreate();
            _rebuilds = World.GetOrCreateSystemManaged<PillarRebuildSystem>();
            _segmentRules = World.GetOrCreateSystemManaged<SegmentRuleSystem>();
            _terrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            _waterSystem = World.GetOrCreateSystemManaged<WaterSystem>();
            _models = new PillarModels(EntityManager, World.GetOrCreateSystemManaged<PrefabSystem>(), GetEntityQuery(PillarModels.Query));
            _changedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<RoadDressing>(), ComponentType.ReadOnly<Deleted>() },
                Any = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Node>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            _updatedPillarQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Pillar>(), ComponentType.ReadOnly<Aligned>(), ComponentType.ReadOnly<Owner>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _createdRoadQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Curve>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        protected override void OnUpdate()
        {
            if (_rebuilds.Rebuilt.Count == 0 && _changedQuery.IsEmptyIgnoreFilter && _updatedPillarQuery.IsEmptyIgnoreFilter) return;
            _hasGround = false;
            _done.Clear();
            for (int i = 0; i < _rebuilds.Rebuilt.Count; i++)
            {
                Entity owner = _rebuilds.Rebuilt[i];
                if (EntityManager.Exists(owner) && !EntityManager.HasComponent<Deleted>(owner) && _done.Add(owner)) Renew(owner, rebuilt: true);
            }
            if (!_changedQuery.IsEmptyIgnoreFilter) HandOver();
            RenewMoved();
        }

        /// <summary>The game can also fit a pillar below its deck again without a rebuild of the
        /// road, when something else had it look at the pillar.</summary>
        private void RenewMoved()
        {
            if (_updatedPillarQuery.IsEmptyIgnoreFilter) return;
            using var owners = _updatedPillarQuery.ToComponentDataArray<Owner>(Allocator.Temp);
            for (int i = 0; i < owners.Length; i++)
            {
                Entity owner = owners[i].m_Owner;
                if (EntityManager.Exists(owner) && !EntityManager.HasComponent<Deleted>(owner) && BridgePillars.HasChanges(EntityManager, owner)
                    && _done.Add(owner)) Renew(owner, rebuilt: false);
            }
        }

        // ----- which pillar an entry is about -------------------------------------------

        /// <summary>Makes the changes of a road or node again. An entry whose pillar the game does
        /// not put up at the moment, as while the road is on the ground, waits.</summary>
        private void Renew(Entity owner, bool rebuilt)
        {
            BridgePillars.Collect(EntityManager, owner, _pillars);
            using var entries = EntityManager.GetBuffer<RoadDressing>(owner, isReadOnly: true).ToNativeArray(Allocator.Temp);
            int count = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].kind != RoadDressingKind.Pillar) continue;
                RoadDressing entry = entries[i];
                int at = rebuilt ? FindRebuilt(entry) : FindMoved(entry);
                if (at < 0) continue;
                Entity pillar = _pillars[at];
                _pillars.RemoveAt(at);
                Apply(owner, pillar, ref entry);
                WriteBack(owner, i, entry);
                count++;
            }
            if (count > 0) log.Debug($"road dressing: {owner.Index}: {count} pillars changed");
        }

        private void WriteBack(Entity owner, int at, in RoadDressing entry)
        {
            var entries = EntityManager.GetBuffer<RoadDressing>(owner);
            entries[at] = entry;
        }

        /// <summary>Of the pillars the game has put up anew the one that is where the old one was,
        /// the nearer of two columns; or else the nearest with the same number.</summary>
        private int FindRebuilt(in RoadDressing entry)
        {
            int atPlace = -1, sameNumber = -1;
            float nearest = kNear, nearestSame = float.MaxValue;
            for (int i = 0; i < _pillars.Count; i++)
            {
                if (!BridgePillars.IsFor(entry, BridgePillars.PartOf(EntityManager, _pillars[i]))) continue;
                float distance = math.distance(EntityManager.GetComponentData<Transform>(_pillars[i]).m_Position.xz, entry.place.xz);
                if (distance < nearest)
                {
                    nearest = distance;
                    atPlace = i;
                }
                if (distance < nearestSame && EntityManager.GetComponentData<Aligned>(_pillars[i]).m_SubObjectIndex == entry.index)
                {
                    nearestSame = distance;
                    sameNumber = i;
                }
            }
            return atPlace >= 0 ? atPlace : sameNumber;
        }

        /// <summary>A pillar that is back at its place in the game or has the game's model again, or
        /// -1 when the change is still there.</summary>
        private int FindMoved(in RoadDressing entry)
        {
            int best = -1;
            float nearest = kAtRest;
            for (int i = 0; i < _pillars.Count; i++)
            {
                if (!BridgePillars.IsFor(entry, BridgePillars.PartOf(EntityManager, _pillars[i]))) continue;
                float3 position = EntityManager.GetComponentData<Transform>(_pillars[i]).m_Position;
                if (!entry.Removed && BridgePillars.IsAt(entry, position) && HasItsModel(entry, _pillars[i])) return -1;
                float distance = math.distance(position.xz, entry.place.xz);
                if (distance >= nearest) continue;
                nearest = distance;
                best = i;
            }
            return best;
        }

        /// <summary>Whether the pillar has the model of its entry, as far as there is one to
        /// have. AlignSystem picks the model of a beam anew each time it looks at one.</summary>
        private bool HasItsModel(in RoadDressing entry, Entity pillar)
        {
            if (!entry.HasModel) return true;
            Entity model = _models.Find(entry);
            return model == Entity.Null || model == EntityManager.GetComponentData<PrefabRef>(pillar).m_Prefab;
        }

        /// <summary>Hands the entries of roads and nodes that are going to the pillars that have
        /// taken the place of theirs.</summary>
        private void HandOver()
        {
            using var gone = _changedQuery.ToEntityArray(Allocator.Temp);
            using var pillars = _updatedPillarQuery.ToEntityArray(Allocator.Temp);
            using var roads = _createdRoadQuery.ToComponentDataArray<Curve>(Allocator.Temp);
            int kept = 0, dropped = 0;
            for (int i = 0; i < gone.Length; i++)
            {
                using var entries = EntityManager.GetBuffer<RoadDressing>(gone[i], isReadOnly: true).ToNativeArray(Allocator.Temp);
                for (int k = 0; k < entries.Length; k++)
                {
                    RoadDressing entry = entries[k];
                    if (entry.kind != RoadDressingKind.Pillar) continue;
                    Entity pillar = FindSuccessor(pillars, entry, out Entity owner);
                    if (pillar == Entity.Null)
                    {
                        // Roads the player bulldozed are not counted.
                        if (_segmentRules.IsTaken(gone[i]) || RunsAt(roads, entry.place)) dropped++;
                        continue;
                    }
                    Apply(owner, pillar, ref entry);
                    var target = EntityManager.HasBuffer<RoadDressing>(owner) ? EntityManager.GetBuffer<RoadDressing>(owner) : EntityManager.AddBuffer<RoadDressing>(owner);
                    target.Add(entry);
                    _done.Add(owner);
                    kept++;
                }
            }
            DroppedSettings.Add(DroppedKind.BridgePillar, dropped);
            if (kept + dropped > 0) log.Debug($"road dressing: {kept} changed pillars handed over, {dropped} dropped");
        }

        private Entity FindSuccessor(NativeArray<Entity> pillars, in RoadDressing entry, out Entity owner)
        {
            owner = Entity.Null;
            Entity best = Entity.Null;
            float nearest = kTakenOver;
            for (int i = 0; i < pillars.Length; i++)
            {
                // One that was handed over already is gone, or has an entry.
                if (!BridgePillars.IsPillar(EntityManager, pillars[i], out Entity its) || !BridgePillars.IsFor(entry, BridgePillars.PartOf(EntityManager, pillars[i]))) continue;
                float3 position = EntityManager.GetComponentData<Transform>(pillars[i]).m_Position;
                float distance = math.distance(position.xz, entry.place.xz);
                if (distance >= nearest || HasEntryAt(its, position)) continue;
                nearest = distance;
                best = pillars[i];
                owner = its;
            }
            return best;
        }

        private bool HasEntryAt(Entity owner, float3 position)
        {
            if (!EntityManager.HasBuffer<RoadDressing>(owner)) return false;
            var entries = EntityManager.GetBuffer<RoadDressing>(owner, isReadOnly: true);
            for (int i = 0; i < entries.Length; i++)
                if (entries[i].kind == RoadDressingKind.Pillar && !entries[i].Removed && BridgePillars.IsAt(entries[i], position)) return true;
            return false;
        }

        private static bool RunsAt(NativeArray<Curve> roads, float3 place)
        {
            for (int i = 0; i < roads.Length; i++)
                if (MathUtils.Distance(roads[i].m_Bezier.xz, place.xz, out _) < kOnRoad) return true;
            return false;
        }

        // ----- the change itself ----------------------------------------------------------

        /// <summary>Changes a pillar that stands where the game has just put it, and notes in the
        /// entry where that was and where it stands now.</summary>
        private void Apply(Entity owner, Entity pillar, ref RoadDressing entry)
        {
            Transform transform = EntityManager.GetComponentData<Transform>(pillar);
            entry.place = transform.m_Position;
            entry.stands = transform.m_Position;
            entry.index = EntityManager.GetComponentData<Aligned>(pillar).m_SubObjectIndex;
            bool hasDeck = BridgeDeck.TryRead(EntityManager, owner, transform, out BridgeDeck deck);
            if (hasDeck)
            {
                if (math.dot(entry.heading, deck.heading) < 0f) entry.nudge = -entry.nudge;
                entry.heading = deck.heading;
            }
            if (entry.Removed)
            {
                Remove(owner, pillar);
                return;
            }

            if (entry.HasModel)
            {
                Entity model = _models.Find(entry);
                if (model == Entity.Null) log.Debug($"road dressing: '{entry.modelName}' is not installed, a pillar of {owner.Index} keeps the game's model");
                else if (model != EntityManager.GetComponentData<PrefabRef>(pillar).m_Prefab) pillar = Exchange(owner, pillar, model);
                transform = EntityManager.GetComponentData<Transform>(pillar);
            }
            // The road below decides where one stands that has its foot on it.
            if (hasDeck && !entry.nudge.Equals(float2.zero) && !BridgePillars.IsAttached(EntityManager, pillar))
                MoveTo(pillar, transform, deck.Move(transform, deck.Clamp(entry.nudge, BridgePillars.WidthOf(EntityManager, pillar))));
            FitToGround(owner, pillar);
            EntityManager.MarkUpdated(pillar);
            entry.stands = EntityManager.GetComponentData<Transform>(pillar).m_Position;
        }

        /// <summary>Puts a pillar of another model in the place of this one, with its top as high
        /// below the deck.</summary>
        private Entity Exchange(Entity owner, Entity old, Entity model)
        {
            Transform transform = EntityManager.GetComponentData<Transform>(old);
            if ((BridgePillars.FlagsOf(EntityManager, owner, old) & SubObjectFlags.AnchorTop) != 0)
                transform.m_Position.y += TopOf(EntityManager.GetComponentData<PrefabRef>(old).m_Prefab) - TopOf(model);
            Elevation? elevation = EntityManager.HasComponent<Elevation>(old) ? EntityManager.GetComponentData<Elevation>(old) : (Elevation?)null;
            Entity made = RoadObjects.Make(EntityManager, owner, model, transform, elevation);
            // The pillars are listed with the road by SubObjectSystem and its helpers, which leave
            // out what is Secondary; they have run already, so the list is kept here.
            EntityManager.RemoveComponent<Secondary>(made);
            EntityManager.AddComponentData(made, EntityManager.GetComponentData<Aligned>(old));
            if (EntityManager.HasComponent<PlaceableObjectData>(model)
                && (EntityManager.GetComponentData<PlaceableObjectData>(model).m_Flags & Game.Objects.PlacementFlags.Attached) != 0)
            {
                Attached attached = EntityManager.HasComponent<Attached>(old) ? EntityManager.GetComponentData<Attached>(old) : default;
                EntityManager.AddComponentData(made, attached);
                if (attached.m_Parent != Entity.Null && attached.m_Parent != owner && EntityManager.HasBuffer<SubObject>(attached.m_Parent))
                    EntityManager.GetBuffer<SubObject>(attached.m_Parent).Add(new SubObject(made));
            }
            EntityManager.GetBuffer<SubObject>(owner).Add(new SubObject(made));
            Remove(owner, old);
            if (EntityManager.HasBuffer<Game.Prefabs.SubObject>(model)) _rebuilds.Complete(made);
            return made;
        }

        /// <summary>How far above its own zero a model reaches the deck.</summary>
        private float TopOf(Entity prefab)
        {
            float top = EntityManager.GetComponentData<ObjectGeometryData>(prefab).m_Bounds.max.y;
            return EntityManager.HasComponent<PlaceableObjectData>(prefab) ? top - EntityManager.GetComponentData<PlaceableObjectData>(prefab).m_PlacementOffset.y : top;
        }

        /// <summary>As AlignSystem removes a pillar (RemoveObject), with what stands on it.</summary>
        private void Remove(Entity owner, Entity pillar)
        {
            Entity parent = EntityManager.HasComponent<Attached>(pillar) ? EntityManager.GetComponentData<Attached>(pillar).m_Parent : Entity.Null;
            if (parent != owner) TakeOffList(parent, pillar);
            TakeOffList(owner, pillar);
            _children.Clear();
            RoadObjects.CollectChildren(EntityManager, pillar, _children);
            for (int i = 0; i < _children.Count; i++) RoadObjects.Remove(EntityManager, _children[i]);
            RoadObjects.Remove(EntityManager, pillar);
        }

        private void TakeOffList(Entity owner, Entity pillar)
        {
            if (owner == Entity.Null || !EntityManager.Exists(owner) || !EntityManager.HasBuffer<SubObject>(owner)) return;
            var objects = EntityManager.GetBuffer<SubObject>(owner);
            for (int i = objects.Length - 1; i >= 0; i--)
                if (objects[i].m_SubObject == pillar) objects.RemoveAt(i);
        }

        /// <summary>What stands on the pillar goes along with it, as in AlignSystem.</summary>
        private void MoveTo(Entity pillar, Transform from, Transform to)
        {
            EntityManager.SetComponentData(pillar, to);
            _children.Clear();
            RoadObjects.CollectChildren(EntityManager, pillar, _children);
            Transform inverse = ObjectUtils.InverseTransform(from);
            for (int i = 0; i < _children.Count; i++)
            {
                Transform child = EntityManager.GetComponentData<Transform>(_children[i]);
                EntityManager.SetComponentData(_children[i], ObjectUtils.LocalToWorld(to, ObjectUtils.WorldToLocal(inverse, child)));
                EntityManager.MarkUpdated(_children[i]);
            }
        }

        /// <summary>Has the pillar end at the ground or the water below it, as AlignSystem.AlignHeight
        /// does. Its top stays where it is.</summary>
        private void FitToGround(Entity owner, Entity pillar)
        {
            SubObjectFlags flags = BridgePillars.FlagsOf(EntityManager, owner, pillar);
            if ((flags & SubObjectFlags.OnGround) == 0) return;
            Transform transform = EntityManager.GetComponentData<Transform>(pillar);
            ReadGround();
            WaterUtils.SampleHeight(ref _water, ref _terrain, transform.m_Position, out float terrain, out float water, out float depth);
            float ground = depth >= kWaterDepth ? water : terrain;

            Entity prefab = EntityManager.GetComponentData<PrefabRef>(pillar).m_Prefab;
            Bounds3 bounds = EntityManager.GetComponentData<ObjectGeometryData>(prefab).m_Bounds;
            if (EntityManager.HasComponent<Stack>(pillar))
            {
                Stack stack = EntityManager.GetComponentData<Stack>(pillar);
                stack.m_Range.min = ground - transform.m_Position.y + bounds.min.y;
                stack.m_Range.max = bounds.max.y;
                if (EntityManager.HasComponent<StackData>(prefab))
                {
                    StackData data = EntityManager.GetComponentData<StackData>(prefab);
                    if (ground > terrain)
                    {
                        stack.m_Range.min = math.min(stack.m_Range.min, stack.m_Range.max - MathUtils.Size(data.m_FirstBounds) - MathUtils.Size(data.m_LastBounds));
                        stack.m_Range.min = math.max(stack.m_Range.min, terrain - transform.m_Position.y + bounds.min.y);
                    }
                    BatchDataHelpers.AlignStack(ref stack, data, start: false, end: true);
                }
                EntityManager.SetComponentData(pillar, stack);
            }
            else if ((flags & (SubObjectFlags.AnchorTop | SubObjectFlags.AnchorCenter)) == 0)
            {
                transform.m_Position.y = ground;
                EntityManager.SetComponentData(pillar, transform);
            }
        }

        private void ReadGround()
        {
            if (_hasGround) return;
            _hasGround = true;
            _terrain = _terrainSystem.GetHeightData();
            _water = _waterSystem.GetSurfaceData(out JobHandle waterJobs);
            waterJobs.Complete();
        }
    }
}
