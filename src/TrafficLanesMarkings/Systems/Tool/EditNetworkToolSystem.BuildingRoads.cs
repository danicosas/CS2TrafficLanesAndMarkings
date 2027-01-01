using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Roads that stay with their building. A road on the building's lot cannot leave it (Unlock),
    // so a click there marks the building instead (EditableBuildingRoads), and from then on the
    // other modes change its roads as they are. This is all they share for that: which of these
    // roads they may change, and what a definition needs besides.
    //
    // A definition names the building, or the upgrade the road came with, as the owner of what it
    // makes (CreationDefinition.m_Owner), as the game does when a building builds its roads
    // (BuildingConstructionSystem.CreateSubNet). The game then lists the new road with the building
    // (SubNetReferencesSystem) and leaves the building itself out of what the road must not touch
    // (Net.ValidationHelpers.ObjectIterator). A node where such a road ends gets the same owner,
    // whatever it had (GenerateNodesSystem.CreateNodesJob): one of the city becomes the building's,
    // as with a building that is placed beside a road, and one of an upgrade would become the main
    // building's, so no road is built between those two. A road without an owner leaves the nodes
    // theirs.
    //
    // Heights: for a road with an owner the game measures the height above the ground from the
    // building, not from the terrain (CourseSplitSystem.CalculateElevation), and only at ends whose
    // course has a parent mesh, or for a road marked as new. When it moves a building it gives one
    // to each end at a node that stores a height, be it zero (ObjectToolBaseSystem.UpdateSubNets).
    // So does KeepLevel, but for a height of zero only where the ground is about as high as the
    // building; elsewhere the road would become a bridge or a cut.
    //
    // A road that was bought for the building as an upgrade of it: made again it stays one only as
    // a road to pay for (RoadDefinitions.WriteSameRoad), and the game ties such a road to nothing
    // but what the same building owns, and has it split only roads bought like it
    // (CourseSplitSystem.CanConnect).
    //
    // What a building does to its roads later: with each level, and when its construction ends, it
    // removes them all and builds those of its asset (BuildingConstructionSystem.UpdatePrefab); an
    // upgrade removes the roads in its place (ObjectToolBaseSystem.UpdateSubNets). The player is
    // told so when marking.
    public partial class EditNetworkToolSystem
    {
        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHintUnlockOffer = "editNetwork.unlock.offer";
        public const string kHintUnlockMarked = "editNetwork.unlock.marked";
        public const string kMessageUnlockMarkOn = "editNetwork.unlock.markOn";
        public const string kMessageUnlockMarkOff = "editNetwork.unlock.markOff";
        public const string kMessageBuildingService = "editNetwork.building.service";
        public const string kMessageBuildingUpgrade = "editNetwork.building.upgrade";
        public const string kMessageBuildingMixed = "editNetwork.building.mixed";
        public const string kMessageBuildingHeight = "editNetwork.building.height";

        // What a road of the city must not touch of the building it is lent to in the preview of an
        // arrangement (PreviewOwnerOf).
        private readonly List<BuildingGround.Part> _lotGround = new List<BuildingGround.Part>();

        // How long the list of roads a building's parking is reached from is used, in seconds.
        private const float kWaysSeconds = 0.5f;

        // Unlock: the building a click marks, or takes the mark off, or Entity.Null.
        private Entity _markBuilding;

        // The roads and nodes the parking of a building is reached from, and when they were listed.
        private readonly HashSet<Entity> _ways = new HashSet<Entity>();
        private Entity _waysOf;
        private float _waysTime;

        private string UnlockHintKey => _markBuilding == Entity.Null ? kHintUnlock : IsMarked(_markBuilding) ? kHintUnlockMarked : kHintUnlockOffer;

        private bool IsMarked(Entity building) => EntityManager.HasComponent<EditableBuildingRoads>(building);

        private void ToggleMark()
        {
            bool marked = IsMarked(_markBuilding);
            SetMark(_markBuilding, !marked);
            ShowMessage(marked ? kMessageUnlockMarkOff : kMessageUnlockMarkOn);
            _markBuilding = Entity.Null;
            ClearUnlock();
        }

        private void SetMark(Entity building, bool open)
        {
            if (open) EntityManager.AddComponentData(building, new EditableBuildingRoads { editable = true });
            else EntityManager.RemoveComponent<EditableBuildingRoads>(building);
            log.Debug($"EditNetworkToolSystem: roads of building {building.Index} {(open ? "open" : "closed")} to the tools");
        }

        /// <summary>Opens the building's roads to the tools, for a city file
        /// (Systems.City.BuildingRoadsFileKind). False when none of its roads has to stay because of
        /// the building's lot: Unlock never offers the mark there.</summary>
        internal bool OpenRoadsOf(Entity building)
        {
            if (IsMarked(building)) return true;
            if (!CanMark(building)) return false;
            SetMark(building, open: true);
            return true;
        }

        private bool CanMark(Entity building)
        {
            var roads = new List<Entity>();
            BuildingRoads.Collect(EntityManager, building, roads);
            if (roads.Count == 0) return false;
            // The plan of a click with Shift. One road held on the lot is enough, even if others can
            // go: Unlock offers the mark at that road once they have gone or the game refused them.
            StartUnlockPlan(roads[0], all: true);
            bool can = roads.Exists(road => CheckUnlock(road, building) == kOnLot);
            // The mode, if it is at work, plans anew.
            ClearUnlock();
            return can;
        }

        private Entity OwnerOf(Entity road) => BuildingRoads.OwnerOf(EntityManager, road);

        /// <summary>Why the road must not be changed because of what it belongs to (a message key),
        /// or null. <paramref name="locked"/> is what the mode says about a road that is not open to
        /// it.</summary>
        private string CheckOwner(Entity road, string locked)
        {
            if (!HasOwner(road)) return null;
            if (BuildingRoads.IsLocked(EntityManager, road)) return locked;
            Entity building = BuildingRoads.TopBuilding(EntityManager, road);
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (building != _waysOf || now > _waysTime + kWaysSeconds)
            {
                _ways.Clear();
                BuildingRoads.CollectParkingWays(EntityManager, building, _ways);
                _waysOf = building;
                _waysTime = now;
            }
            return BuildingRoads.IsServiceRoad(EntityManager, road, _ways) ? kMessageBuildingService : null;
        }

        /// <summary>The same for a road that is deleted and made again.</summary>
        private string CheckOwnerToRemake(Entity road, string locked)
            => CheckOwner(road, locked) ?? (CanRemakeBought(road) ? null : kMessageBuildingUpgrade);

        private bool IsBoughtUpgrade(Entity road) => HasOwner(road) && EntityManager.HasComponent<Game.Buildings.ServiceUpgrade>(road);

        /// <summary>False for a road bought as an upgrade that the game would not tie to its own
        /// ends again.</summary>
        private bool CanRemakeBought(Entity road)
        {
            var ends = EntityManager.GetComponentData<Edge>(road);
            return CanTieBought(road, ends.m_Start) && CanTieBought(road, ends.m_End);
        }

        /// <summary>Whether the game ties the road, if it was bought as an upgrade, to a node or a
        /// road: only when the building it was bought for owns that.</summary>
        private bool CanTieBought(Entity road, Entity net)
            => !IsBoughtUpgrade(road) || BuildingRoads.TopBuilding(EntityManager, net) == OwnerOf(road);

        /// <summary>Whether the game removes the node once these roads, all that end there, are
        /// gone: one that belongs to a building goes only with a road of the same owner
        /// (GenerateNodesSystem.CanDelete).</summary>
        private bool GoesWith(Entity node, List<Entity> roads)
            => !HasOwner(node) || roads.Exists(road => OwnerOf(road) == OwnerOf(node));

        /// <summary>Whether the two belong to two buildings, or one to a building and one to an
        /// upgrade of it. A road between them belongs to one of the two only: it would take the
        /// node of the other away from it, and the game allows it on the lot of its own
        /// only.</summary>
        private bool HaveTwoOwners(Entity a, Entity b) => HasOwner(a) && HasOwner(b) && OwnerOf(a) != OwnerOf(b);

        /// <summary>Whether a new road of the building at that height would become a bridge or a cut
        /// although it lies on the ground: the game takes the height above the building for that
        /// above the ground (CourseSplitSystem.CalculateElevation).</summary>
        private bool IsOffBuildingLevel(Entity owner, Entity type, float height)
            => EntityManager.TryGetComponent(owner, out Game.Objects.Transform building)
               && math.abs(height - building.m_Position.y) >= EntityManager.GetComponentData<NetGeometryData>(type).m_ElevationLimit;

        private bool IsOffBuildingLevel(Entity owner, Entity type, Entity node)
            => math.all(ElevationOf(node).m_Elevation == 0f) && IsOffBuildingLevel(owner, type, EntityManager.GetComponentData<Node>(node).m_Position.y);

        /// <summary>For the course of a road that is made again: has its ends, if it is a building's,
        /// keep their height above the building, or lie on the ground.</summary>
        private void KeepLevel(ref NetCourse course, Entity road)
        {
            if (!HasOwner(road)) return;
            ref CoursePos start = ref course.m_StartPosition;
            ref CoursePos end = ref course.m_EndPosition;
            // The game puts a node that belongs to nobody yet where the course says.
            if (EntityManager.TryGetComponent(start.m_Entity, out Node startNode)) start.m_Position = startNode.m_Position;
            if (EntityManager.TryGetComponent(end.m_Entity, out Node endNode)) end.m_Position = endNode.m_Position;

            Entity type = PrefabOf(road);
            float limit = EntityManager.GetComponentData<NetGeometryData>(type).m_ElevationLimit;
            bool startRaised = IsRaised(start, limit), endRaised = IsRaised(end, limit);
            // Only with both ends held does the road keep its own heights in between
            // (GenerateEdgesSystem.GenerateEdge); one alone would only give its middle a height.
            bool held = (startRaised || IsHeld(start, road, type)) && (endRaised || IsHeld(end, road, type))
                        && (startRaised || endRaised || !IsOffBuildingLevel(OwnerOf(road), type, MathUtils.Position(course.m_Curve, 0.5f).y));
            start.m_ParentMesh = held || startRaised ? 0 : -1;
            end.m_ParentMesh = held || endRaised ? 0 : -1;
        }

        private bool IsRaised(CoursePos end, float limit)
        {
            float2 elevation = end.m_Entity != Entity.Null ? ElevationOf(end.m_Entity).m_Elevation : end.m_Elevation;
            return math.any(math.abs(elevation) >= limit);
        }

        /// <summary>Whether what is at the end of the course stores a height, and a road there stays
        /// one on the ground.</summary>
        private bool IsHeld(CoursePos end, Entity road, Entity type)
            => EntityManager.HasComponent<Elevation>(end.m_Entity) && !IsOffBuildingLevel(OwnerOf(road), type, end.m_Position.y);

        /// <summary>For the course of a road that stays the same one: the road, if it is a
        /// building's, keeps the heights the course gives it.</summary>
        private static void HoldLevel(ref NetCourse course)
        {
            course.m_StartPosition.m_ParentMesh = 0;
            course.m_EndPosition.m_ParentMesh = 0;
        }

        /// <summary>The owner a road gets in the preview of an arrangement: its own, or, for a road
        /// of the city that ends at a node of a building that moves, that building. The game allows
        /// such an end on the building's lot by the owner of the node it stands for
        /// (Net.ValidationHelpers.ValidateEdge, GetNetNode), and a node that moves stands for none in
        /// the preview. As a road of the building it is left out of that test altogether; what it
        /// must not do all the same is looked at in <see cref="LiesOnLot"/>. The road itself never
        /// gets that owner: the click does not build the preview.</summary>
        private Entity PreviewOwnerOf(Entity road)
        {
            if (HasOwner(road)) return OwnerOf(road);
            var ends = EntityManager.GetComponentData<Edge>(road);
            Entity owner = _arrangement.TryGetPlace(EntityManager, ends.m_Start, out _) ? OwnerOf(ends.m_Start) : Entity.Null;
            return owner == Entity.Null && _arrangement.TryGetPlace(EntityManager, ends.m_End, out _) ? OwnerOf(ends.m_End) : owner;
        }

        /// <summary>Whether a road of the city with a borrowed owner lies on that building's ground
        /// other than with the junction at the building's own node.</summary>
        private bool LiesOnLot(Entity road, Entity preview)
        {
            if (HasOwner(road) || PreviewOwnerOf(road) == Entity.Null) return false;
            Entity building = BuildingRoads.TopBuilding(EntityManager, preview);
            var volumes = GetComponentLookup<CollisionVolumeData>(true);
            _lotGround.Clear();
            BuildingGround.Collect(EntityManager, building, ref volumes, _lotGround);
            if (BuildingGround.MeetsRoad(EntityManager, preview, _lotGround)) return true;
            var ends = EntityManager.GetComponentData<Edge>(road);
            var shown = EntityManager.GetComponentData<Edge>(preview);
            return (BuildingRoads.TopBuilding(EntityManager, ends.m_Start) != building && BuildingGround.MeetsRoadEnd(EntityManager, preview, shown.m_Start, _lotGround))
                   || (BuildingRoads.TopBuilding(EntityManager, ends.m_End) != building && BuildingGround.MeetsRoadEnd(EntityManager, preview, shown.m_End, _lotGround));
        }

        /// <summary>The upgrades of a building's road as its definition needs them: a bridge says so
        /// there, as when the game moves a building.</summary>
        private CompositionFlags UpgradesToRemake(Entity road)
        {
            EntityManager.TryGetComponent(road, out Upgraded upgraded);
            if (HasOwner(road) && EntityManager.TryGetComponent(road, out Composition composition)
                && EntityManager.TryGetComponent(composition.m_Edge, out NetCompositionData data))
                upgraded.m_Flags.m_General |= data.m_Flags.m_General & CompositionFlags.General.Elevated;
            return upgraded.m_Flags;
        }

        /// <summary>Whether the game lets the preview be built and spares the building it is for.
        /// Where a road of a grown building meets another road, the game does not object but
        /// demolishes the building (Net.ValidationHelpers.NetIterator.CheckOverlap).</summary>
        private bool IsAllowed()
        {
            if (!GetAllowApply()) return false;
            if (_warningQuery.IsEmptyIgnoreFilter) return true;
            using (var edges = _previewEdgeQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    Entity building = BuildingRoads.TopBuilding(EntityManager, edges[i]);
                    if (building != Entity.Null && IsMarked(building) && EntityManager.HasComponent<Warning>(building)) return false;
                }
            }
            return true;
        }

        /// <summary>Whether the network of the preview is one built into a road; those made for a
        /// building have an owner too.</summary>
        private bool IsBuiltIn(Entity previewEdge)
            => EntityManager.TryGetComponent(previewEdge, out Owner owner) && !EntityManager.HasComponent<Game.Objects.Transform>(owner.m_Owner);
    }
}
