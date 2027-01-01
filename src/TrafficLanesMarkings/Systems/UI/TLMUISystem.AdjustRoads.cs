using System.Collections.Generic;
using Game.UI;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    /// <summary>A street the route runs along; mirrored by AdjustStreetVM in
    /// hooks/useAdjustRoads.ts. <c>id</c> tells it apart while the route stays;
    /// <c>reachesPast</c>: it has roads outside the route.</summary>
    public class AdjustStreetVM
    {
        public int id;
        public string name = "";
        public bool reachesPast;
    }

    /// <summary>A pinned route of the city (PinnedRouteSystem); mirrored by PinnedRouteVM in
    /// hooks/useAdjustRoads.ts.</summary>
    public class PinnedRouteVM
    {
        public int id;
        public string name = "";
    }

    // The Adjust Roads panel (mods/adjust-roads-panel.tsx): the route the tool has picked,
    // what each bundle button can do on it, and what the last press did. The buttons are
    // passed on to AdjustRoadsToolSystem, which carries them out in its next update. Also the
    // names of the route's streets and the city's pinned routes.
    //
    // A street is renamed as the game's own window does it (TitleSection.OnRename). The game has
    // one name per street and no way to name a part of one: NameSystem keeps the name under the
    // street's entity, and AggregateSystem joins two streets that run on into each other whenever
    // a road of theirs changes (CombineAggregate), so a street divided for a name of its own would
    // not stay divided.
    public partial class TLMUISystem
    {
        private ValueBindingHelper<AdjustRoadsVM> _adjustRoads;
        private ValueBindingHelper<ToolboxLayoutVM> _adjustRoadsLayout;
        private AdjustRoadsToolSystem _adjustTool;
        private NameSystem _nameSystem;
        private PinnedRouteSystem _pinnedRoutes;
        private ulong _lastAdjustRoadsHash;
        private readonly List<Entity> _streetScratch = new List<Entity>();
        private readonly List<(int id, string name)> _pinnedScratch = new List<(int id, string name)>();

        private void CreateAdjustRoadsBindings()
        {
            _adjustTool = World.GetOrCreateSystemManaged<AdjustRoadsToolSystem>();
            _nameSystem = World.GetOrCreateSystemManaged<NameSystem>();
            _pinnedRoutes = World.GetOrCreateSystemManaged<PinnedRouteSystem>();
            _adjustRoads = CreateBinding("GetAdjustRoads", new AdjustRoadsVM());
            _adjustRoadsLayout = CreateBinding("GetAdjustRoadsLayout", ParseSpeedPaletteLayout(Mod.Settings?.AdjustRoadsLayout));
            CreateTrigger<int, bool>("AdjustRoadsRun", (bundle, remove) => _adjustTool.Request((Bundle)bundle, remove));
            CreateTrigger<int, string>("RenameAdjustRoadsStreet", OnRenameStreet);
            CreateTrigger<string, string>("PinAdjustRoadsRoute", (name, defaultName) => _adjustTool.PinRoute(name, defaultName));
            CreateTrigger<int>("PickPinnedRoute", id => _adjustTool.RequestPinned(id));
            CreateTrigger<int, string>("RenamePinnedRoute", (id, name) => _pinnedRoutes.Rename(id, name));
            CreateTrigger<int>("RemovePinnedRoute", id => _pinnedRoutes.Remove(id));
            // Sent once when a drag of the panel ends.
            CreateTrigger<int, int>("SetAdjustRoadsLayout", OnSetAdjustRoadsLayout);
        }

        /// <summary>Gives a street of the route another name; an empty one gives it back the
        /// game's.</summary>
        private void OnRenameStreet(int id, string name)
        {
            RouteUtils.CollectStreets(EntityManager, _adjustTool.Route, _streetScratch);
            Entity street = _streetScratch.Find(other => other.Index == id);
            if (street != Entity.Null) _nameSystem.SetCustomName(street, name?.Trim());
        }

        private void OnSetAdjustRoadsLayout(int x, int y)
        {
            var vm = new ToolboxLayoutVM { x = System.Math.Max(0, x), y = System.Math.Max(0, y) };
            if (Mod.Settings != null)
            {
                Mod.Settings.AdjustRoadsLayout = PlaceText(vm);
                Mod.Settings.Apply();
            }
            _adjustRoadsLayout.Value = vm;
        }

        private void RefreshAdjustRoads()
        {
            var tool = _adjustTool;
            bool active = tool != null && tool.IsActive;
            var h = Fnv1a.Create();
            h.Add(active);
            if (active)
            {
                h.Add(tool.Revision);
                h.Add(tool.ReportSerial);
                h.Add(_pinnedRoutes.Version);
                // The names can change without the route: renamed here, or a road that went
                // elsewhere on the street.
                RouteUtils.CollectStreets(EntityManager, tool.Route, _streetScratch);
                for (int i = 0; i < _streetScratch.Count; i++)
                {
                    h.Add(_streetScratch[i]);
                    h.Add(RouteUtils.ReachesPast(EntityManager, _streetScratch[i], tool.Route));
                    h.Add(_nameSystem.TryGetCustomName(_streetScratch[i], out string name) ? name.GetHashCode() : 0);
                }
            }
            if (h.Value == _lastAdjustRoadsHash) return;
            _lastAdjustRoadsHash = h.Value;
            _adjustRoads.Value = active ? BuildAdjustRoads(tool) : new AdjustRoadsVM();
        }

        private AdjustRoadsVM BuildAdjustRoads(AdjustRoadsToolSystem tool)
        {
            var route = tool.Route;
            var vm = new AdjustRoadsVM
            {
                active = true,
                hasRoute = !route.IsEmpty,
                roads = route.edges.Count,
                lengthM = (int)math.round(route.length),
                junctions = tool.Junctions.Count,
                closed = route.closed,
                ring = tool.IsRing,
                ringSpeed = tool.RingSpeedDisplay,
                ringSpeedMph = tool.RingSpeedMph,
            };
            if (vm.hasRoute)
            {
                RouteUtils.CollectStreets(EntityManager, route, _streetScratch);
                vm.streets = _streetScratch.Count;
                vm.streetNames = new AdjustStreetVM[_streetScratch.Count];
                for (int i = 0; i < vm.streetNames.Length; i++)
                {
                    vm.streetNames[i] = new AdjustStreetVM
                    {
                        id = _streetScratch[i].Index,
                        name = _nameSystem.GetRenderedLabelName(_streetScratch[i]) ?? "",
                        reachesPast = RouteUtils.ReachesPast(EntityManager, _streetScratch[i], route),
                    };
                }
                vm.name = vm.streetNames.Length > 0 ? vm.streetNames[0].name : "";
            }
            _pinnedRoutes.GetRoutes(_pinnedScratch);
            vm.pinned = new PinnedRouteVM[_pinnedScratch.Count];
            for (int i = 0; i < vm.pinned.Length; i++)
                vm.pinned[i] = new PinnedRouteVM { id = _pinnedScratch[i].id, name = _pinnedScratch[i].name };
            vm.bundles = new AdjustBundleVM[AdjustRoadsToolSystem.kBundleCount];
            for (int i = 0; i < vm.bundles.Length; i++)
            {
                var state = tool.GetState((Bundle)i);
                vm.bundles[i] = new AdjustBundleVM { offered = state.offered, on = state.on, items = state.items };
            }

            var report = tool.LastReport;
            if (report != null)
            {
                vm.report = new AdjustReportVM
                {
                    serial = tool.ReportSerial,
                    bundle = (int)report.bundle,
                    removed = report.removed,
                    junctions = report.junctions.Count,
                    roads = report.roads.Count,
                    skipped = DescribeSkips(report.skipped),
                    off = PartsSwitchedOff(report.partsOff),
                    noLanes = PartsWithoutLanes(report.partsOff),
                };
            }
            return vm;
        }

        // Also for the Roundabout builder window.
        private static AdjustSkipVM[] DescribeSkips(Dictionary<SkipReason, int> skips)
        {
            var vms = new List<AdjustSkipVM>();
            foreach (var pair in skips)
                vms.Add(new AdjustSkipVM { reason = SkipKey(pair.Key), count = pair.Value });
            return vms.ToArray();
        }

        // The parts a set-up left out (BundleReport.partsOff), told apart by the reason. Also for the
        // Roundabout builder window.
        private static string[] PartsSwitchedOff(List<string> parts) => parts.FindAll(part => !BulkRuleUtils.MissesLanes(part)).ToArray();

        private static LeftOutVM PartsWithoutLanes(List<string> parts)
        {
            var vm = new LeftOutVM { parts = parts.FindAll(BulkRuleUtils.MissesLanes).ToArray() };
            if (vm.parts.Length > 0) vm.builder = ModConflicts.OtherBuilder(ModConflicts.Job.Lanes);
            return vm;
        }

        // camelCase of the enum value; the UI names the text "adjustRoads.skip.<key>".
        private static string SkipKey(SkipReason reason)
        {
            string name = reason.ToString();
            return char.ToLowerInvariant(name[0]) + name.Substring(1);
        }
    }
}
