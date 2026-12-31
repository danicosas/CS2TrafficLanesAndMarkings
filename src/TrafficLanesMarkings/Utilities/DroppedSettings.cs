using System;
using System.Collections.Generic;
using Game.PSI;
using Game.SceneFlow;
using Game.UI.Localization;
using TrafficLanesMarkings.Localization;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>What a road change can make TLM drop. Each name has two texts in LocaleEN.cs,
    /// for one and for more.</summary>
    public enum DroppedKind
    {
        LaneConnector,
        LaneArrow,
        PrioritySign,
        JunctionRule,
        TrafficLightProgram,
        TrafficLightRoad,
        LaneSpeedLimit,
        VehicleRestriction,
        RoadLine,
        RoadDrawing,
        SpeedLimit,
        ParkingBan,
    }

    /// <summary>
    /// Tells the player what a road change made TLM drop. The code that drops a setting counts
    /// it here (Modification4 and Modification5); TLMUISystem shows the counts of the frame as
    /// one notification of the game, which goes away by itself or on a click. Main thread only.
    /// </summary>
    public static class DroppedSettings
    {
        // The text is read in the game's notifications panel, which the player opens first.
        private const float kNoticeSeconds = 30f;

        private static readonly int[] s_Counts = new int[Enum.GetValues(typeof(DroppedKind)).Length];
        private static bool s_Any;
        private static int s_LastNotice;

        /// <summary>Counts what was dropped. What goes while a city loads is no road change of
        /// the player's and stays in the log only.</summary>
        public static void Add(DroppedKind kind, int count = 1)
        {
            if (count <= 0 || GameManager.instance.isGameLoading) return;
            s_Counts[(int)kind] += count;
            s_Any = true;
        }

        /// <summary>Called every frame by TLMUISystem.</summary>
        public static void ShowNotice()
        {
            if (!s_Any) return;
            s_Any = false;
            var parts = new List<string>();
            for (int i = 0; i < s_Counts.Length; i++)
            {
                if (s_Counts[i] == 0) continue;
                string key = s_Counts[i] == 1 ? $"{(DroppedKind)i}.One" : $"{(DroppedKind)i}.More";
                parts.Add(Lookup(key).Replace("{COUNT}", s_Counts[i].ToString()));
                s_Counts[i] = 0;
            }
            string text = Lookup("Text").Replace("{LIST}", string.Join(", ", parts));
            // An id of its own for each change, so a second change does not overwrite the first.
            string id = $"{nameof(TrafficLanesMarkings)}.Dropped.{++s_LastNotice}";
            NotificationSystem.Pop(id, kNoticeSeconds, LocalizedString.Value(Lookup("Title")), LocalizedString.Value(text),
                onClicked: () => NotificationSystem.Pop(id));
        }

        private static string Lookup(string name)
        {
            string id = LocaleEN.DroppedId(name);
            return GameManager.instance.localizationManager.activeDictionary.TryGetValue(id, out string text) ? text : name;
        }
    }
}
