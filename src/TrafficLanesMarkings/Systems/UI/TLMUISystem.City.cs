using System;
using Game;
using Game.SceneFlow;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    /// <summary>The road types whose defaults the last markings export wrote, import added or
    /// reset cleared, and those the import left out. Goes with <see cref="CityWindowVM.result"/>; zero for
    /// every other action.</summary>
    public class CityTypeDefaultsVM
    {
        public int types;
        public int skipped;
    }

    // The city window (mods/city-window.tsx): Policies, Features and Maintenance for the
    // loaded city. The values live in CitySettingsSystem and the actions in
    // CityMaintenanceSystem; this publishes them and passes on what the player clicks.
    public partial class TLMUISystem
    {
        // Keys of the maintenance actions on the wire, by MaintenanceAction value.
        private static readonly string[] kMaintenanceKeys =
        {
            "", "clearTraffic", "removeParked", "resetRules", "resetMarkings", "export", "import",
            "exportMarkings", "importMarkings",
            // Not on the Maintenance tab: asked for through RunCityTool (TLMUISystem.CityTools.cs).
            "removeTypes",
        };

        private ValueBindingHelper<CityWindowVM> _cityWindow;
        private ValueBindingHelper<CityTypeDefaultsVM> _cityTypeDefaults;
        private ValueBindingHelper<ToolboxLayoutVM> _cityWindowLayout;
        private ulong _lastCityHash;
        private int _lastMaintenanceSerial;

        private void CreateCityBindings()
        {
            _cityWindow = CreateBinding("GetCityWindow", new CityWindowVM());
            _cityTypeDefaults = CreateBinding("GetCityTypeDefaults", new CityTypeDefaultsVM());
            _cityWindowLayout = CreateBinding("GetCityWindowLayout", ParseSpeedPaletteLayout(Mod.Settings?.CityWindowLayout));
            // Sent once when a drag of the window ends.
            CreateTrigger<int, int>("SetCityWindowLayout", OnSetCityWindowLayout);
            // Feature switches are named by their tool's key.
            CreateTrigger<string, bool>("SetCityFeature", OnSetCityFeature);
            CreateTrigger<string, int>("SetCityPolicy", OnSetCityPolicy);
            CreateTrigger<string>("RunCityMaintenance", OnRunCityMaintenance);
            CreateCityToolsBindings();
            CreateCityFileBindings();
        }

        private void OnSetCityWindowLayout(int x, int y)
        {
            var vm = new ToolboxLayoutVM { x = Math.Max(0, x), y = Math.Max(0, y) };
            if (Mod.Settings != null)
            {
                Mod.Settings.CityWindowLayout = PlaceText(vm);
                Mod.Settings.Apply();
            }
            _cityWindowLayout.Value = vm;
        }

        private void OnSetCityFeature(string toolKey, bool on)
        {
            if (!CityFeatures.TryGetFeature(toolKey, out Feature feature))
            {
                log.Warn($"SetCityFeature: no feature switch for tool '{toolKey}'");
                return;
            }
            CitySettingsSystem.SetFeature(feature, on);
        }

        private void OnSetCityPolicy(string key, int value)
        {
            PolicyDefinition definition = CityPolicies.Find(key);
            if (definition == null)
            {
                log.Warn($"SetCityPolicy: unknown policy '{key}'");
                return;
            }
            CitySettingsSystem.SetPolicy(definition.id, value);
        }

        private void OnRunCityMaintenance(string key)
        {
            int action = Array.IndexOf(kMaintenanceKeys, key);
            if (action <= 0)
            {
                log.Warn($"RunCityMaintenance: unknown action '{key}'");
                return;
            }
            if (!CityMaintenanceSystem.Request((MaintenanceAction)action))
                log.Debug($"RunCityMaintenance: '{key}' refused, another action is running or no city is loaded");
        }

        /// <summary>A feature whose tool is missing (a hidden UseVanilla... setting) or was
        /// taken away for the session (ModConflicts) cannot be used whatever its switch says.</summary>
        private static bool IsFeatureLocked(string toolKey)
        {
            if (ModConflicts.IsToolBlocked(toolKey)) return true;
            if (toolKey == CityFeatures.kRoadSignsKey) return false;
            var tools = TLMToolSystemBase.Tools;
            for (int i = 0; i < tools.Count; i++)
            {
                if (tools[i].ToolKey == toolKey) return false;
            }
            return true;
        }

        // Reasons on the wire (CityFeatureVM and CityPolicyVM).
        private const string kLockedLanes = "lanes";
        private const string kLockedRoutes = "routes";

        /// <summary>Why a locked feature is: TLM does not build the lanes or the routes it needs;
        /// empty for anything else.</summary>
        private static string FeatureLockReason(string toolKey, bool lanes, bool routes)
        {
            if (!lanes && Array.IndexOf(CityFeatures.LaneTools, toolKey) >= 0) return kLockedLanes;
            return !routes && toolKey == VehicleRestrictionToolSystem.kToolKey ? kLockedRoutes : "";
        }

        /// <summary>Why a policy does nothing in this session; empty when it works.</summary>
        private static string PolicyLockReason(PolicyNeeds needs, bool lanes, bool routes)
        {
            if (!lanes && (needs & PolicyNeeds.Lanes) != 0) return kLockedLanes;
            return !routes && (needs & PolicyNeeds.Routes) != 0 ? kLockedRoutes : "";
        }

        private void RefreshCityWindow()
        {
            RefreshCityTools();
            RefreshCityFiles();
            bool available = GameManager.instance.gameMode.IsGame() && CitySettingsSystem.HasCity;
            int serial = CityMaintenanceSystem.Serial;
            bool busy = CityMaintenanceSystem.Busy || CityFileSystem.Busy;

            var h = Fnv1a.Create();
            h.Add(available);
            h.Add(CitySettingsSystem.Version);
            h.Add(serial);
            h.Add(busy);
            h.Add(TLMToolSystemBase.Tools.Count);
            bool lanes = TlmBuildsLanes();
            bool routes = !IsFeatureLocked(VehicleRestrictionToolSystem.kToolKey);
            h.Add(lanes);
            for (int i = 0; i < CityFeatures.All.Length; i++)
                h.Add(IsFeatureLocked(CityFeatures.ToolKey(CityFeatures.All[i])));
            if (h.Value == _lastCityHash) return;
            _lastCityHash = h.Value;

            MaintenanceResult last = CityMaintenanceSystem.Last;
            // The marking panel's hover indices point at rows that are gone after a reset.
            if (serial != _lastMaintenanceSerial && last.action == MaintenanceAction.ResetMarkings) ClearUIHover();
            _lastMaintenanceSerial = serial;

            var vm = new CityWindowVM { available = available, busy = busy };
            if (available)
            {
                CitySettings settings = CitySettingsSystem.Current;
                if (!lanes) vm.lanesBy = ModConflicts.OtherBuilder(ModConflicts.Job.Lanes);
                if (!routes) vm.routesBy = ModConflicts.OtherBuilder(ModConflicts.Job.Routes);
                vm.features = new CityFeatureVM[CityFeatures.All.Length];
                for (int i = 0; i < vm.features.Length; i++)
                {
                    Feature feature = CityFeatures.All[i];
                    string key = CityFeatures.ToolKey(feature);
                    vm.features[i] = new CityFeatureVM
                    {
                        key = key,
                        on = settings.IsOn(feature),
                        locked = IsFeatureLocked(key),
                        reason = FeatureLockReason(key, lanes, routes),
                    };
                }

                var policies = CityPolicies.All;
                vm.policies = new CityPolicyVM[policies.Count];
                for (int i = 0; i < policies.Count; i++)
                {
                    PolicyDefinition definition = policies[i];
                    string reason = PolicyLockReason(definition.needs, lanes, routes);
                    vm.policies[i] = new CityPolicyVM
                    {
                        key = definition.key,
                        group = (int)definition.group,
                        kind = (int)definition.kind,
                        value = settings.GetRaw((int)definition.id),
                        min = definition.min,
                        max = definition.max,
                        step = definition.step,
                        choices = definition.choices,
                        locked = reason.Length > 0,
                        reason = reason,
                    };
                }

                vm.filePath = CityMaintenanceSystem.FilePath;
                vm.markingsFilePath = CityMaintenanceSystem.MarkingsFilePath;
                vm.result = new CityResultVM
                {
                    action = kMaintenanceKeys[(int)last.action],
                    ok = last.ok,
                    a = last.a,
                    b = last.b,
                    closedWays = last.closedWays,
                    openWays = last.openWays,
                    detail = last.detail ?? "",
                    error = last.error ?? "",
                    serial = serial,
                };
            }
            _cityWindow.Value = vm;
            _cityTypeDefaults.Value = new CityTypeDefaultsVM { types = last.types, skipped = last.typesSkipped };
        }
    }
}
