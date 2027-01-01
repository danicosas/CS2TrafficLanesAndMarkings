using Game.SceneFlow;
using TrafficLanesMarkings.Localization;
using TrafficLanesMarkings.Systems.City;

namespace TrafficLanesMarkings.Systems.UI
{
    /// <summary>Reset stuck vehicles (StuckVehicleSystem): <c>busy</c> while a run lasts;
    /// once <c>finished</c>, how many vehicles got a new route and how many were removed.</summary>
    public class StuckVehiclesVM
    {
        public bool busy;
        public bool finished;
        public int rerouted;
        public int removed;
    }

    // The City tools tab of the city window (mods/city-tools-tab.tsx). Its switch and its two
    // tick lists are policies of the city (PolicyGroup.CityTools) and travel with the others;
    // here are the two buttons, which ask first, and what Reset stuck vehicles did.
    public partial class TLMUISystem
    {
        private ValueBindingHelper<StuckVehiclesVM> _stuckVehicles;
        private int _lastStuckSerial;

        private void CreateCityToolsBindings()
        {
            _stuckVehicles = CreateBinding("GetStuckVehicles", new StuckVehiclesVM());
            CreateTrigger<string>("RunCityTool", OnRunCityTool);
        }

        private void OnRunCityTool(string key)
        {
            switch (key)
            {
                case "removeTypes":
                    AskCityTool("RemoveTypes", () =>
                    {
                        if (!CityMaintenanceSystem.Request(MaintenanceAction.RemoveTypes))
                            log.Debug("RunCityTool: removeTypes refused, another action is running or no city is loaded");
                    });
                    break;
                case "resetStuck":
                    AskCityTool("ResetStuck", () =>
                    {
                        if (!StuckVehicleSystem.Request())
                            log.Debug("RunCityTool: resetStuck refused, a run is going or no city is loaded");
                    });
                    break;
                default:
                    log.Warn($"RunCityTool: unknown tool '{key}'");
                    break;
            }
        }

        private static void AskCityTool(string name, System.Action confirmed)
            => ModConflicts.Confirm(CityToolText(name + ".Title"), CityToolText(name + ".Text"), CityToolText(name + ".Yes"), CityToolText("No"), confirmed);

        private static string CityToolText(string name)
            => GameManager.instance.localizationManager.activeDictionary.TryGetValue(LocaleEN.CityToolsId(name), out string text) ? text : name;

        private void RefreshCityTools()
        {
            int serial = StuckVehicleSystem.Serial;
            if (serial == _lastStuckSerial) return;
            _lastStuckSerial = serial;
            _stuckVehicles.Value = new StuckVehiclesVM
            {
                busy = StuckVehicleSystem.Busy,
                finished = StuckVehicleSystem.Finished,
                rerouted = StuckVehicleSystem.Rerouted,
                removed = StuckVehicleSystem.Removed,
            };
        }
    }
}
