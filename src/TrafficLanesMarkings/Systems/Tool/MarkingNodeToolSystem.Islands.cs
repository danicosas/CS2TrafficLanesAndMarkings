using System;
using Game.UI;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Systems.UI;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Raised islands (MarkingFillKind.Island): the look picked for the next one, and the check of every
    // change to the drawings of the selection that can put one somewhere. An island closes the ways
    // through the junction that cross it (CustomLaneSystem.Islands.cs); the player is told which. It is
    // refused on a lane of a road, which nothing can close, and it needs the player's yes in the game's
    // confirmation window when a lane would have no way on. While the game or another mod builds the
    // lanes an island closes nothing: it is drawn all the same, and the player is told that.
    public partial class MarkingNodeToolSystem
    {
        // Message keys; each needs an entry in MESSAGES in the UI's mods/toolbar.tsx.
        public const string kMessageIslandCloses = "markings.island.closes";
        public const string kMessageIslandOnLane = "markings.island.onLane";
        public const string kMessageIslandNoClosing = "markings.island.noClosing";

        private const int kNoIsland = -1;

        private NameSystem _nameSystem;
        // An IslandSurface: the next fill drawn is an island with it. kNoIsland: it is none.
        private int _currentIsland = kNoIsland;
        // The player said yes to lanes without a way on, for the change that is being made again.
        private bool _deadEndsConfirmed;
        // A turn of the mouse wheel over a dot is several changes: it asks once.
        private const float kAskAgainSeconds = 0.5f;
        private float _askedUntil;

        /// <summary>The surface of the island the next fill will be, or -1 when it will be none or
        /// takes its settings from a template.</summary>
        public int CurrentIsland => _currentIsland;

        /// <summary>The next fills drawn are raised islands with this surface, until a fill style or a
        /// template is picked.</summary>
        public void SetCurrentIsland(int surface)
        {
            if (surface < 0 || surface > (int)IslandSurface.Cliff) return;
            _fillTemplate = null;
            _currentIsland = surface;
            log.Debug($"tool: UI set next area → {(IslandSurface)surface} island");
        }

        private string IslandHintKey => _selectedEdge != Entity.Null ? "markings.area.island.edge"
            : TLMUISystem.TlmBuildsLanes() ? "markings.area.island" : "markings.area.island.noClosing";

        private bool DrawsIsland => _currentIsland != kNoIsland || (_fillTemplate != null && _fillTemplate.fillKind == MarkingFillKind.Island);

        /// <summary>Gives a fill that was just drawn what was picked for it, if that is an
        /// island.</summary>
        private void SetUpIsland(ref MarkingArea area)
        {
            if (_currentIsland != kNoIsland) area.MakeIsland((IslandSurface)_currentIsland);
            else if (_fillTemplate != null && _fillTemplate.fillKind == MarkingFillKind.Island)
            {
                area.fillKind = MarkingFillKind.Island;
                area.SetIsland(_fillTemplate.islandSurface, _fillTemplate.islandHeightM, _fillTemplate.kerbWidthM, _fillTemplate.cornerRadiusM);
            }
        }

        /// <summary>Makes a change to what is drawn on the selected junction or road, and takes it back
        /// when an island may not be where it would be then; false, with a message or a question, in
        /// that case. <paramref name="again"/> is what the player asked for, done once more after a yes
        /// to the question. Every change that can move, add or show an island goes through here.</summary>
        public bool ChangeDrawing(Action change, Action again)
        {
            Entity owner = _selectedNode;
            var before = new DrawingSnapshot(EntityManager, owner);
            var outlines = IslandLanes.Outlines(EntityManager, owner);
            change();
            if (!IslandLanes.HasIslands(EntityManager, owner)) return true;

            var effect = IslandLanes.Judge(EntityManager, owner, outlines);
            if (effect.roadLane != Entity.Null)
            {
                before.Restore();
                ShowMessage(kMessageIslandOnLane, IslandLanes.LaneName(EntityManager, _nameSystem, effect.roadLane));
                return false;
            }
            if (!TLMUISystem.TlmBuildsLanes())
            {
                if (effect.closed.Count > 0) ShowMessage(kMessageIslandNoClosing, IslandLanes.WayNames(EntityManager, _nameSystem, owner, effect.closed));
                return true;
            }
            var check = World.GetOrCreateSystemManaged<IslandCheckSystem>();
            if (effect.closed.Count == 0)
            {
                check.Accept(owner, effect);
                return true;
            }
            string ways = IslandLanes.WayNames(EntityManager, _nameSystem, owner, effect.closed);
            if (effect.deadEnds.Count > 0 && !_deadEndsConfirmed)
            {
                before.Restore();
                float now = UnityEngine.Time.realtimeSinceStartup;
                bool asked = now < _askedUntil;
                _askedUntil = now + kAskAgainSeconds;
                if (asked) return false;
                string lanes = IslandLanes.LaneNames(EntityManager, _nameSystem, owner, effect.deadEnds);
                ModConflicts.Confirm(IslandLanes.Text("Confirm.Title"), IslandLanes.Text("Confirm.Text").Replace("{LANES}", ModConflicts.Escape(lanes)),
                    IslandLanes.Text("Confirm.Yes"), IslandLanes.Text("Confirm.No"), () => DoConfirmed(owner, again));
                return false;
            }
            check.Accept(owner, effect);
            ShowMessage(kMessageIslandCloses, ways);
            log.Debug($"tool: islands on node #{owner.Index} close {effect.closed.Count} way(s), {effect.deadEnds.Count} lane(s) have no way on");
            return true;
        }

        private void DoConfirmed(Entity owner, Action again)
        {
            if (!IsActive || _selectedNode != owner || !EntityManager.Exists(owner)) return;
            _deadEndsConfirmed = true;
            try
            {
                again();
            }
            finally
            {
                _deadEndsConfirmed = false;
            }
        }

        /// <summary>The same for a road of the stretch of the selected one, which is left as it is when
        /// an island would lie on a lane there: it then counts as skipped.</summary>
        private bool ChangeRoadInStretch(Entity road, Func<bool> change)
        {
            var before = new DrawingSnapshot(EntityManager, road);
            var outlines = IslandLanes.Outlines(EntityManager, road);
            if (!change()) return false;
            if (!IslandLanes.HasIslands(EntityManager, road) || IslandLanes.Judge(EntityManager, road, outlines).roadLane == Entity.Null) return true;
            before.Restore();
            return false;
        }
    }
}
