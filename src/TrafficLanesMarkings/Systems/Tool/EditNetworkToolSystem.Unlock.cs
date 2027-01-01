using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using UnityEngine.InputSystem;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Unlock: after Network Multitool's Unlock segment. Points at a road that belongs to a building;
    // a click makes it an ordinary road, with Shift all roads of the building that can go. In the
    // first game that was a flag on the road; here it is the road's owner, so the road leaves its
    // building for good.
    //
    // A road: its own definition without an owner. The game takes the owner off the road and the
    // road off the building's list (ApplyNetSystem). Nothing else changes, and nothing has to be
    // paid.
    //
    // A node goes when the last road of the building there does. For a node the game reads a missing
    // owner as "as before", so its definition says Delete, as when the building itself is removed: a
    // node where roads end stays then, without an owner (GenerateNodesSystem.CreateNodesJob).
    //
    // What stays with its building, because the building would suffer or the road would not be free:
    // see CheckUnlock. On the building's lot the game's own validation objects to a road that is not
    // the building's, now and at every later change of the road or of the building. The preview
    // shows that only for the road itself; the junctions at its ends still count as the building's
    // there. So both are looked at beforehand (BuildingGround).
    //
    // For a road on the lot a click does something else: it opens the building's roads to the other
    // modes and to TLM's other tools, and the roads stay the building's. While they are open, a
    // click on any road of the building closes them again. See
    // EditNetworkToolSystem.BuildingRoads.cs.
    //
    // The building keeps a note of where the road ran, so that it does not build the road again
    // when it levels up (UnlockedRoadSystem).
    public partial class EditNetworkToolSystem
    {
        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHintUnlock = "editNetwork.unlock";
        public const string kMessageUnlockPoint = "editNetwork.unlock.point";
        public const string kMessageUnlockFree = "editNetwork.unlock.free";
        public const string kMessageUnlockOther = "editNetwork.unlock.other";
        public const string kMessageUnlockUnsupported = "editNetwork.unlock.unsupported";
        public const string kMessageUnlockOutside = "editNetwork.unlock.outside";
        public const string kMessageUnlockService = "editNetwork.unlock.service";
        public const string kMessageUnlockConnection = "editNetwork.unlock.connection";
        public const string kMessageUnlockRefused = "editNetwork.unlock.refused";
        public const string kMessageUnlockDone = "editNetwork.unlock.done";
        public const string kMessageUnlockDoneSome = "editNetwork.unlock.doneSome";

        // Among the reasons why a road cannot leave its building the one that is not shown: the
        // click marks the building then.
        private const string kOnLot = "lot";

        // The road under the cursor the plan was made for, and whether for all roads of its
        // building.
        private Entity _unlockRoad;
        private bool _unlockAll;
        // The plan: the roads and nodes that go, or why the road cannot (a message key).
        private readonly List<Entity> _unlockRoads = new List<Entity>();
        private readonly List<Entity> _unlockNodes = new List<Entity>();
        private string _unlockRefusal;
        // Roads that would go but for something the plan or its preview showed, and why.
        private readonly Dictionary<Entity, string> _unlockHeld = new Dictionary<Entity, string>();
        // Counts the plans. The one to show, or 0, and the one the current preview was written for.
        private int _unlockPlans;
        private int _unlock;
        private int _previewUnlock;

        private readonly List<Entity> _unlockCandidates = new List<Entity>();
        private readonly HashSet<Entity> _parkingWays = new HashSet<Entity>();
        // What of the building a road that is not its own must not touch.
        private readonly List<BuildingGround.Part> _unlockGround = new List<BuildingGround.Part>();

        private void ClearUnlock()
        {
            _unlock = 0;
            _unlockRoad = Entity.Null;
            _unlockRoads.Clear();
            _unlockNodes.Clear();
            _unlockHeld.Clear();
            _unlockRefusal = null;
        }

        private void UpdateUnlock()
        {
            if (!HitSomething) return;
            Entity road = HitEntity;
            if (!EntityManager.HasComponent<Edge>(road) || !EntityManager.HasComponent<Road>(road))
            {
                _refusal = kMessageUnlockPoint;
                return;
            }
            var curve = EntityManager.GetComponentData<Curve>(road).m_Bezier;
            MathUtils.Distance(curve.xz, CursorWorldPos.xz, out float t);
            _ringPosition = MathUtils.Position(curve, t);
            _ringDiameter = RoadWidth(road);
            Entity building = BuildingRoads.TopBuilding(EntityManager, road);
            if (building != Entity.Null && IsMarked(building))
            {
                ClearUnlock();
                _markBuilding = building;
                return;
            }

            bool all = Keyboard.current != null && Keyboard.current.shiftKey.isPressed;
            if (road != _unlockRoad || all != _unlockAll || _unlockRoads.Exists(planned => !HasOwner(planned)))
            {
                StartUnlockPlan(road, all);
            }
            // The preview of an earlier frame: which roads the game objects to.
            else if (_unlockRoads.Count > 0 && _previewUnlock == _unlockPlans && HoldRefusedRoads()) PlanUnlock();

            if (_unlockRefusal == kOnLot)
            {
                _markBuilding = building;
                return;
            }
            _refusal = _unlockRefusal;
            if (_refusal != null) return;
            _unlock = _unlockPlans;
            // With Shift the other roads can go even when this one cannot.
            if (!_unlockRoads.Contains(road)) _ringDiameter = 0f;
        }

        private void StartUnlockPlan(Entity road, bool all)
        {
            ClearUnlock();
            _unlockRoad = road;
            _unlockAll = all;
            PlanUnlock();
        }

        /// <summary>Works out which roads and nodes a click lets go.</summary>
        private void PlanUnlock()
        {
            _unlockPlans++;
            _unlockRoads.Clear();
            _unlockNodes.Clear();
            Entity building = BuildingRoads.TopBuilding(EntityManager, _unlockRoad);
            _unlockCandidates.Clear();
            _parkingWays.Clear();
            _unlockGround.Clear();
            if (building != Entity.Null)
            {
                BuildingRoads.CollectParkingWays(EntityManager, building, _parkingWays);
                var volumes = GetComponentLookup<CollisionVolumeData>(true);
                BuildingGround.Collect(EntityManager, building, ref volumes, _unlockGround);
                if (_unlockAll) BuildingRoads.Collect(EntityManager, building, _unlockCandidates);
            }
            if (!_unlockCandidates.Contains(_unlockRoad)) _unlockCandidates.Add(_unlockRoad);
            for (int i = 0; i < _unlockCandidates.Count; i++)
                if (CheckUnlock(_unlockCandidates[i], building) == null) _unlockRoads.Add(_unlockCandidates[i]);

            // A road that stays can keep others: its nodes stay as well, and the building finds its
            // road through it.
            while (HoldNeededRoads()) { }
            for (int i = 0; i < _unlockRoads.Count; i++)
            {
                var ends = EntityManager.GetComponentData<Edge>(_unlockRoads[i]);
                if (LeavesBuilding(ends.m_Start) && !_unlockNodes.Contains(ends.m_Start)) _unlockNodes.Add(ends.m_Start);
                if (LeavesBuilding(ends.m_End) && !_unlockNodes.Contains(ends.m_End)) _unlockNodes.Add(ends.m_End);
            }
            _unlockRefusal = _unlockRoads.Count > 0 ? null : CheckUnlock(_unlockRoad, building);
        }

        /// <summary>Why the road cannot leave its building (a message key), or null.</summary>
        private string CheckUnlock(Entity road, Entity building)
        {
            if (_unlockHeld.TryGetValue(road, out string why)) return why;
            if (!HasOwner(road)) return kMessageUnlockFree;
            if (building == Entity.Null) return kMessageUnlockOther;
            if (!EntityManager.HasComponent<NetGeometryData>(PrefabOf(road)) || !CanJoin(road, PrefabOf(road))) return kMessageUnlockUnsupported;
            var ends = EntityManager.GetComponentData<Edge>(road);
            if (EntityManager.HasComponent<Game.Net.OutsideConnection>(ends.m_Start) || EntityManager.HasComponent<Game.Net.OutsideConnection>(ends.m_End)) return kMessageUnlockOutside;
            if (BuildingGround.MeetsRoad(EntityManager, road, _unlockGround)) return kOnLot;
            return BuildingRoads.IsServiceRoad(EntityManager, road, _parkingWays) ? kMessageUnlockService : null;
        }

        /// <summary>Takes one road out of the plan that the building needs to find its road, or that
        /// would leave a junction that reaches onto the building's lot; false when there is
        /// none.</summary>
        private bool HoldNeededRoads()
        {
            for (int i = 0; i < _unlockRoads.Count; i++)
            {
                Entity road = _unlockRoads[i];
                var ends = EntityManager.GetComponentData<Edge>(road);
                string why = LeavesOnLot(ends.m_Start) || LeavesOnLot(ends.m_End) ? kOnLot
                    : !BuildingRoads.KeepsConnection(EntityManager, _netSearchSystem, road, _unlockRoads) ? kMessageUnlockConnection
                    : null;
                if (why == null) continue;
                _unlockHeld[road] = why;
                _unlockRoads.RemoveAt(i);
                return true;
            }
            return false;
        }

        /// <summary>Whether the node would leave the building and the junction there touches the
        /// building's ground: no road at it, the city's own included, could be changed any
        /// more.</summary>
        private bool LeavesOnLot(Entity node)
            => LeavesBuilding(node) && EndingAt(node).Exists(edge => BuildingGround.MeetsRoadEnd(EntityManager, edge, node, _unlockGround));

        /// <summary>Whether the node belongs to the building and no road, track or path of a
        /// building ends there once the planned roads are gone.</summary>
        private bool LeavesBuilding(Entity node)
            => HasOwner(node) && !EndingAt(node).Exists(edge => HasOwner(edge) && !_unlockRoads.Contains(edge));

        /// <summary>Holds the roads back that the game does not allow without their building;
        /// false when there is none.</summary>
        private bool HoldRefusedRoads()
        {
            bool found = false;
            using (var edges = _previewEdgeQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    Entity road = EntityManager.GetComponentData<Temp>(edges[i]).m_Original;
                    if (!EntityManager.HasComponent<Error>(edges[i]) || !_unlockRoads.Contains(road)) continue;
                    _unlockHeld[road] = kMessageUnlockRefused;
                    found = true;
                }
            }
            return found;
        }

        private void WriteUnlock(EntityCommandBuffer commandBuffer)
        {
            for (int i = 0; i < _unlockRoads.Count; i++) WriteInPlace(commandBuffer, _unlockRoads[i], turned: false, owner: Entity.Null);
            for (int i = 0; i < _unlockNodes.Count; i++)
            {
                var node = EntityManager.GetComponentData<Node>(_unlockNodes[i]);
                Entity definition = commandBuffer.CreateEntity();
                commandBuffer.AddComponent(definition, new CreationDefinition { m_Original = _unlockNodes[i], m_Flags = CreationFlags.Delete });
                commandBuffer.AddComponent(definition, default(Updated));
                var course = MakeCourse(new Bezier4x3(node.m_Position, node.m_Position, node.m_Position, node.m_Position), _unlockNodes[i], _unlockNodes[i]);
                course.m_StartPosition.m_Rotation = node.m_Rotation;
                course.m_EndPosition.m_Rotation = node.m_Rotation;
                commandBuffer.AddComponent(definition, course);
            }
        }

        private void UnlockClicked()
        {
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            if (_markBuilding != Entity.Null)
            {
                ToggleMark();
                return;
            }
            // Only what is on screen can be built; without a preview there is nothing yet.
            if (_unlock == 0 || _unlock != _previewUnlock) return;
            if (!PreviewUnlocks() || !_warningQuery.IsEmptyIgnoreFilter || !GetAllowApply())
            {
                log.Debug($"EditNetworkToolSystem: edge {_unlockRoad.Index} not unlocked");
                ShowMessage(kMessageUnlockRefused);
                return;
            }
            log.Debug($"EditNetworkToolSystem: {_unlockRoads.Count} road(s) and {_unlockNodes.Count} node(s) unlocked, from edge {_unlockRoad.Index}");
            for (int i = 0; i < _unlockRoads.Count; i++) UnlockedRoadSystem.Remember(EntityManager, _unlockRoads[i]);
            ShowMessage(_unlockRoads.Count < _unlockCandidates.Count ? kMessageUnlockDoneSome : kMessageUnlockDone);
            RequestApply();
            ClearUnlock();
            _previewUnlock = 0;
        }

        /// <summary>Whether the preview has each road and node of the plan, still the same one and
        /// without an owner.</summary>
        private bool PreviewUnlocks()
        {
            const TempFlags kOther = TempFlags.Delete | TempFlags.Replace | TempFlags.Combine;
            return CountUnlocked(_previewEdgeQuery, _unlockRoads, kOther) == _unlockRoads.Count
                   && CountUnlocked(_previewNodeQuery, _unlockNodes, kOther) == _unlockNodes.Count;
        }

        private int CountUnlocked(EntityQuery previews, List<Entity> planned, TempFlags other)
        {
            int count = 0;
            using (var entities = previews.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    var temp = EntityManager.GetComponentData<Temp>(entities[i]);
                    if (planned.Contains(temp.m_Original) && (temp.m_Flags & other) == 0 && !EntityManager.HasComponent<Owner>(entities[i])) count++;
                }
            }
            return count;
        }

        private void CollectUnlockRings(List<HoverRing> rings)
        {
            if (_unlock == 0) return;
            for (int i = 0; i < _unlockNodes.Count; i++) AddEndRing(rings, _unlockNodes[i]);
            for (int i = 0; i < _unlockRoads.Count; i++)
            {
                if (_unlockRoads[i] == _unlockRoad || !EntityManager.HasComponent<Curve>(_unlockRoads[i])) continue;
                rings.Add(new HoverRing
                {
                    position = MathUtils.Position(EntityManager.GetComponentData<Curve>(_unlockRoads[i]).m_Bezier, 0.5f),
                    diameter = RoadWidth(_unlockRoads[i]),
                    style = HoverRingStyle.Selected,
                });
            }
        }
    }
}
