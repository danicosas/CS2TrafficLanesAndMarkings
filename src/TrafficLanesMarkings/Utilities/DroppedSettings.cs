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
        RoadEndShape,
        JunctionType,
        TrafficLightChoice,
        MarkingMode,
        RoadDressing,
        PrivateStreet,
        TrainSignal,
        BridgePillar,
        RoadEdging,
        OverheadWires,
        RoadSign,
        PinnedRoute,
        PinnedRoutePart,
        CrosswalkStyle,
        MovedDot,
        /// <summary>Not dropped but missing after it: a road that drives into a junction now and has
        /// no green in its program yet. Its texts are sentences of their own.</summary>
        TrafficLightGreen,
        /// <summary>Not dropped but changed by it: a way through a junction that a raised island closes
        /// now, and a lane whose only way on stays open over one.</summary>
        ClosedWay,
        OpenWay,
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
        // For the kinds that say which ones, by kind; null for none. Each call names those of one
        // junction; a change to many lists the first few, and the count says how many there are.
        private const int kMostNamed = 3;
        private static readonly string[] s_Names = new string[s_Counts.Length];
        private static readonly int[] s_Named = new int[s_Counts.Length];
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

        /// <summary>The same with the names of what it is about, for a kind whose texts have
        /// {NAMES}.</summary>
        public static void Add(DroppedKind kind, int count, string names)
        {
            if (count <= 0 || GameManager.instance.isGameLoading) return;
            Add(kind, count);
            int named = s_Named[(int)kind]++;
            if (named == 0) s_Names[(int)kind] = names;
            else if (named <= kMostNamed) s_Names[(int)kind] += named < kMostNamed ? $"; {names}" : "; ...";
        }

        /// <summary>Called every frame by TLMUISystem.</summary>
        public static void ShowNotice()
        {
            if (!s_Any) return;
            s_Any = false;
            var parts = new List<string>();
            var waiting = new List<string>();
            var islands = new List<string>();
            for (int i = 0; i < s_Counts.Length; i++)
            {
                if (s_Counts[i] == 0) continue;
                string key = s_Counts[i] == 1 ? $"{(DroppedKind)i}.One" : $"{(DroppedKind)i}.More";
                (i == (int)DroppedKind.ClosedWay || i == (int)DroppedKind.OpenWay ? islands : i == (int)DroppedKind.TrafficLightGreen ? waiting : parts)
                    .Add(Lookup(key).Replace("{COUNT}", s_Counts[i].ToString()).Replace("{NAMES}", s_Names[i]));
                s_Counts[i] = 0;
                s_Names[i] = null;
                s_Named[i] = 0;
            }
            var texts = new List<string>();
            if (parts.Count > 0) texts.Add(Lookup("Text").Replace("{LIST}", string.Join(", ", parts)));
            texts.AddRange(waiting);
            if (islands.Count > 0) texts.Add(Lookup("Islands").Replace("{LIST}", string.Join("; ", islands)));
            string text = string.Join(". ", texts);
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
