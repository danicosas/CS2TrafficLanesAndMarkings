using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Finishes a roundabout made of roads once the game has built it: no traffic lights at the
    /// ring, then the rules of Adjust Roads' roundabout bundle (BulkRuleUtils), which ones by the
    /// city's policies for roundabouts (from the start: entries yield and the ring has priority,
    /// ring lanes stay in lane, the exits have a lane of their own, no crossings over the ring, no
    /// parking on it), then the painted apron (<see cref="RingApron"/>). It stores nothing;
    /// each rule is one of the tools' own, to change or take back there.
    ///
    /// A tool hands the roads of the ring over with <see cref="Expect"/> in the frame it has them
    /// built, and can close right after. The work is spread over a few frames, because each step
    /// reads what the game made of the one before: the lights are taken away before the game first
    /// gives the junctions any (as in the first game, where a priority sign takes the lights with
    /// it), the rules need the lanes, and the apron the shape the junctions have without crossings.
    ///
    /// A part whose tool is switched off for the city, or does not run in this session, is left
    /// out; <see cref="LeftOut"/> names it for the window of the tool, <see cref="Skipped"/> and
    /// <see cref="NoRoomForApron"/> what could not be done although its tool is there.
    ///
    /// Modification1, before the marking systems, so what is tagged here is rebuilt in the same
    /// frame.
    /// </summary>
    public partial class RoundaboutSetupSystem : GameSystemBase
    {
        // How long the game may take for a step, in frames.
        private const int kPatience = 60;
        // Between the rules and the apron: the junctions are built again in the first of these, and
        // the lanes that follow from it are there after the second.
        private const int kSettleFrames = 2;

        private enum Step
        {
            /// <summary>The roads are still those of the preview.</summary>
            Built,
            /// <summary>The junctions have no lanes yet, or still have lights.</summary>
            Rules,
            Apron,
        }

        private sealed class Ring
        {
            public List<Entity> roads;
            public Step step;
            public int frames;
        }

        private readonly List<Ring> _rings = new List<Ring>();
        private readonly List<Entity> _junctions = new List<Entity>();
        private readonly Route _route = new Route();
        private CityConfigurationSystem _cityConfigurationSystem;
        private PrefabSystem _prefabSystem;

        /// <summary>Tool keys of the parts the last ring did not get.</summary>
        public List<string> LeftOut { get; } = new List<string>();

        /// <summary>Why rules were left out at junctions of the last ring, and at how
        /// many.</summary>
        public Dictionary<SkipReason, int> Skipped { get; } = new Dictionary<SkipReason, int>();

        /// <summary>The road of the last ring has no room for the apron on its inner side.</summary>
        public bool NoRoomForApron { get; private set; }

        /// <summary>From the tool, in the frame it has the preview applied: the roads of the ring,
        /// which become roads of the city now (ApplyNetSystem.Create).</summary>
        public void Expect(List<Entity> roads)
        {
            _rings.Add(new Ring { roads = roads });
            ClearReport();
        }

        private void ClearReport()
        {
            LeftOut.Clear();
            Skipped.Clear();
            NoRoomForApron = false;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            _cityConfigurationSystem = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            _rings.Clear();
            ClearReport();
        }

        protected override void OnUpdate()
        {
            for (int i = 0; i < _rings.Count; i++)
                if (Advance(_rings[i])) _rings.RemoveAt(i--);
        }

        /// <summary>Does the next step if it can be done now. True when there is nothing more to
        /// do.</summary>
        private bool Advance(Ring ring)
        {
            ring.frames++;
            if (!IsBuilt(ring.roads))
            {
                if (ring.step == Step.Built && ring.frames < kPatience) return false;
                Mod.log.Info($"roundabout: the ring was not built or has changed, step {ring.step} left out");
                return true;
            }
            if (!RouteUtils.Build(EntityManager, ring.roads, _route) || !_route.closed)
            {
                Mod.log.Info("roundabout: the new roads make no ring, nothing set up");
                return true;
            }
            RouteUtils.CollectJunctions(EntityManager, _route, _junctions);

            switch (ring.step)
            {
                case Step.Built:
                    RemoveLights();
                    ring.step = Step.Rules;
                    ring.frames = 0;
                    return false;
                case Step.Rules:
                    if (!IsReady() && ring.frames < kPatience) return false;
                    SetRules();
                    ring.step = Step.Apron;
                    ring.frames = 0;
                    return false;
                default:
                    if (!AdjustRoadsToolSystem.IsAvailable(MarkingNodeToolSystem.kToolKey)) return true;
                    if (ring.frames <= kSettleFrames) return false;
                    int painted = RingApron.Paint(EntityManager, _route);
                    NoRoomForApron = painted == 0;
                    Mod.log.Debug($"roundabout: apron painted in {painted} part(s) on {_route.edges.Count} roads");
                    return true;
            }
        }

        private bool IsBuilt(List<Entity> roads)
            => roads.TrueForAll(road => EntityManager.Exists(road) && !EntityManager.HasComponent<Temp>(road) && !EntityManager.HasComponent<Deleted>(road));

        /// <summary>As the player's own choice, so that no lights come up when a road there is
        /// changed later (TrafficLightChoiceSystem). In the frame the junction is built the game
        /// then gives it none.</summary>
        private void RemoveLights()
        {
            if (!AdjustRoadsToolSystem.IsAvailable(TrafficLightToolSystem.kToolKey)) return;
            for (int i = 0; i < _junctions.Count; i++)
            {
                TrafficLightUtils.SetChoice(EntityManager, _junctions[i], TrafficLightChoiceKind.PlayerOff);
                TrafficLightUtils.MarkJunctionUpdated(EntityManager, _junctions[i]);
            }
        }

        private bool IsReady()
        {
            if (!RouteUtils.IsOneWayRing(EntityManager, _route)) return false;
            bool lightsGo = AdjustRoadsToolSystem.IsAvailable(TrafficLightToolSystem.kToolKey);
            for (int i = 0; i < _junctions.Count; i++)
            {
                if (LaneConnectorUtils.GetState(EntityManager, _junctions[i]) != ConnectorNodeState.Usable) return false;
                if (EntityManager.GetBuffer<Game.Net.SubLane>(_junctions[i], isReadOnly: true).Length == 0) return false;
                if (lightsGo && EntityManager.HasComponent<TrafficLights>(_junctions[i])) return false;
            }
            return true;
        }

        private void SetRules()
        {
            // For the policy that gives the ring a speed limit; 0 where there is none to give.
            bool naSigns = ThemeUtils.IsNorthAmerican(_prefabSystem, _cityConfigurationSystem.defaultTheme);
            if (!BulkRuleUtils.TryGetRingSpeed(EntityManager, _route, Mod.Settings != null && Mod.Settings.SpeedUnitMph, naSigns, out float ringSpeed, out _)) ringSpeed = 0f;
            var report = BulkRuleUtils.Apply(EntityManager, _route, Bundle.Roundabout, BulkContext.ForCity(_cityConfigurationSystem.leftHandTraffic, ringSpeed));
            ClearReport();
            LeftOut.AddRange(report.partsOff);
            foreach (var skip in report.skipped)
            {
                // A ring of one lane needs no rule to stay in lane, so nothing is missing.
                if (skip.Key != SkipReason.OneLane) Skipped.Add(skip.Key, skip.Value);
            }
            // The lights and the apron, which the bundle knows nothing of.
            if (!AdjustRoadsToolSystem.IsAvailable(TrafficLightToolSystem.kToolKey)) LeftOut.Add(TrafficLightToolSystem.kToolKey);
            if (!AdjustRoadsToolSystem.IsAvailable(MarkingNodeToolSystem.kToolKey)) LeftOut.Add(MarkingNodeToolSystem.kToolKey);
            Mod.log.Info($"roundabout: ring of {_route.edges.Count} roads set up, {report.junctions.Count} junctions and {report.roads.Count} roads changed, "
                + $"left out: {(LeftOut.Count == 0 ? "nothing" : string.Join(", ", LeftOut))}, skipped: {(Skipped.Count == 0 ? "nothing" : string.Join(", ", Skipped))}");
        }
    }
}
