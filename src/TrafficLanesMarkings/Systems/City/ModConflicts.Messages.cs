using System;
using System.Collections.Generic;
using System.Reflection;
using Colossal.UI.Binding;
using Game.SceneFlow;
using Game.UI;
using Game.UI.Localization;
using TrafficLanesMarkings.Localization;
using Unity.Entities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// What the player is told about other mods. The question who builds the lanes is the game's
    /// own confirmation dialog with two buttons, and a click saves the option; so is the one who
    /// runs the traffic lights, with three (ModConflicts.Lights.cs), and the one who shapes
    /// junctions, with two (ModConflicts.Shapes.cs). Everything that
    /// needs no answer is the plain message of <see cref="Show"/>. Each is shown once per session
    /// for the same mod and tripwire. The texts are in LocaleEN.cs.
    /// </summary>
    public static partial class ModConflicts
    {
        /// <summary>Who did it. No name: TLM could not tell. Not certain: the likely one, and the
        /// text has to say so.</summary>
        private struct Culprit
        {
            public string name;
            public bool certain;
        }

        private struct ChoiceDialog
        {
            public string title;
            public string message;
            public string keep;
            public string other;
            // Null: only two buttons.
            public string third;
            // Called with kKeepButton, kOtherButton or kThirdButton, never for a dialog closed unanswered.
            public Action<int> answer;
            // Not about other mods: see Confirm.
            public bool isConfirmation;
        }

        // The numbers the dialog calls back with: the confirm button, the first of the other
        // buttons, and 1 for Esc or the close cross. There is no cancel button, so 1 is never an
        // answer: nothing is saved then and the question comes back at the next start.
        private const int kKeepButton = 0;
        private const int kOtherButton = 2;
        private const int kThirdButton = 3;

        private static readonly Queue<ChoiceDialog> s_Choices = new Queue<ChoiceDialog>();
        // A question is on screen. The game keeps one callback, so a second dialog on top of it
        // would get the first one's answer.
        private static bool s_Asking;
        private static readonly FieldInfo kDialogBinding = typeof(AppBindings).GetField("m_ConfirmationDialogBinding", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>After a tripwire: what happened, who does the job now, and what that costs.</summary>
        private static void Tell(Replacement job, Tripwire tripwire, Culprit culprit, Outcome outcome, string builder, bool patchLeft)
        {
            // "The other mod builds them" is an answer already; the log line is enough. It is not
            // an answer about the road markings.
            if (job.job != Job.Markings && Choice == TLMSetting.OtherModLanesEnum.OtherMod) return;

            var text = new List<string>();
            switch (tripwire)
            {
                case Tripwire.SwitchedOff when culprit.name == null:
                    text.Add("Body.DisabledUnknown");
                    if (job.lookalikes.Count > 0) text.Add("Body.Lookalikes");
                    break;
                case Tripwire.SwitchedOff:
                    text.Add("Body.DisabledLikely");
                    break;
                case Tripwire.GameBack:
                    text.Add("Body.GameBack");
                    break;
                case Tripwire.SecondBuilder:
                    text.Add("Body.SecondBuilder");
                    break;
                case Tripwire.Patched:
                    text.Add("Body.Patched");
                    break;
            }

            if (tripwire == Tripwire.Patched && outcome != Outcome.StoodDown) text.Add(patchLeft ? "Done.PatchLeft" : "Done.Unpatched");
            if (outcome == Outcome.TookOver)
            {
                if (tripwire == Tripwire.SwitchedOff) text.Add("Done.SwitchedOn");
                if (tripwire == Tripwire.GameBack) text.Add("Done.GameOff");
                if (builder != null) text.Add("Done.StoodDown");
                if (builder != null && job.job == Job.Lanes) text.Add("Lost.Other");
            }
            else
            {
                text.Add(outcome == Outcome.KeptOn ? "Now.Tlm" : builder != null ? "Now.Mod" : "Now.Game");
            }

            string title = tripwire == Tripwire.SwitchedOff ? "Title.Disabled" : tripwire == Tripwire.Patched ? "Title.Patched" : "Title.SameJob";
            if (outcome != Outcome.TookOver && job.job != Job.Markings && Choice == TLMSetting.OtherModLanesEnum.AskMe)
            {
                Ask(job, title, text, culprit, builder, outcome == Outcome.StoodDown);
                return;
            }
            if (outcome == Outcome.StoodDown) text.Add($"Lost.Tlm.{job.job}");
            if (job.job != Job.Markings) text.Add("Where");
            Show(Fill(title, job, culprit, builder, false), Join(text, job, culprit, builder));
        }

        /// <summary>A job that was left to another mod when TLM loaded: asks the player, if that
        /// is the choice, now that every mod is there and its system can be named.</summary>
        private static void ReportLeft(Replacement job)
        {
            job.leftReported = true;
            ComponentSystemBase other = FindBuilder(job, true);
            string builder = other != null && other != job.vanilla ? DisplayName(other.GetType().Assembly) : null;
            if (other == null)
                log.Warn($"mod check: {job.vanilla.GetType().Name} is off and no replacement of it was recognised; if roads get no lanes, the mod that switched it off did not start properly");
            if (Choice != TLMSetting.OtherModLanesEnum.AskMe) return;
            string name = job.leftTo ?? builder;
            var culprit = new Culprit { name = name, certain = name != null };
            string now = other == job.vanilla ? "Now.Game" : "Now.Mod";
            Ask(job, "Title.SameJob", new List<string> { "Body.Left", now }, culprit, builder ?? name, true);
        }

        // The question, below what happened: what each answer costs, when it takes effect, and
        // where to change it later.
        private static void Ask(Replacement job, string title, List<string> text, Culprit culprit, string builder, bool stoodDown)
        {
            // When comes first: it is the line a player must not miss.
            text.Add(stoodDown ? "When.Tlm" : "When.Keep");
            text.Add($"Lost.Tlm.{job.job}");
            text.Add($"Lost.IfTlm.{job.job}");
            text.Add("Where");
            s_Choices.Enqueue(new ChoiceDialog
            {
                title = Fill(title, job, culprit, builder, false),
                message = Join(text, job, culprit, builder),
                keep = Fill($"Button.Keep.{job.job}", job, culprit, builder, false),
                other = Lookup(stoodDown ? "Button.Tlm.Restart" : "Button.Tlm"),
                answer = OnLanesChoice,
            });
        }

        /// <summary>Shows the next question as soon as the game can. The dialog is an event for
        /// the UI, lost when nothing listens: before the main menu is up, or on a loading
        /// screen. So it waits here until the UI does.</summary>
        private static void ShowNextChoice()
        {
            if (s_Asking || s_Choices.Count == 0 || GameManager.instance.state != GameManager.State.WorldReady) return;
            AppBindings bindings = GameManager.instance.userInterface?.appBindings;
            if (bindings == null || (kDialogBinding?.GetValue(bindings) is EventBindingBase binding && !binding.active)) return;
            ChoiceDialog choice = s_Choices.Dequeue();
            if (!choice.isConfirmation) log.Info($"mod check: asking the player ({choice.title})");
            s_Asking = true;
            var others = new List<LocalizedString> { LocalizedString.Value(choice.other) };
            if (choice.third != null) others.Add(LocalizedString.Value(choice.third));
            bindings.ShowConfirmationDialog(new ConfirmationDialog(
                LocalizedString.Value(choice.title),
                LocalizedString.Value(choice.message),
                LocalizedString.Value(choice.keep),
                null,
                others.ToArray()), button => OnChoice(choice, button));
        }

        private static void OnChoice(ChoiceDialog choice, int button)
        {
            s_Asking = false;
            if (choice.isConfirmation)
            {
                if (button == kKeepButton) choice.answer(button);
                return;
            }
            if (Mod.Settings == null) return;
            if (button != kKeepButton && button != kOtherButton && (button != kThirdButton || choice.third == null))
            {
                log.Info("mod check: closed without a choice, the player is asked again at the next start");
                return;
            }
            choice.answer(button);
        }

        /// <summary>Asks the player before something that cannot be undone, in the same dialog
        /// and the same queue as the questions above: the game keeps one callback, so there may
        /// only ever be one dialog. Anything but the first button, Esc included, means no. For
        /// buttons of TLM's own windows only: the dialog covers those, so a click there proves
        /// that none is open.</summary>
        internal static void Confirm(string title, string message, string yes, string no, Action confirmed)
        {
            // A dialog of the game or another mod on top of a question takes its callback away
            // (AppBindings.cs:381-399), and its answer never comes.
            s_Asking = false;
            s_Choices.Enqueue(new ChoiceDialog
            {
                title = title,
                message = message,
                keep = yes,
                other = no,
                answer = _ => confirmed(),
                isConfirmation = true,
            });
            // Now, and not at the watchdog's next look: that one ends when it fails.
            ShowNextChoice();
        }

        private static void OnLanesChoice(int button)
        {
            Mod.Settings.OtherModLanes = button == kOtherButton ? TLMSetting.OtherModLanesEnum.TLM : TLMSetting.OtherModLanesEnum.OtherMod;
            Mod.Settings.Apply();
            log.Info($"mod check: the player chose {Mod.Settings.OtherModLanes}");
        }

        private static string Join(List<string> keys, Replacement job, Culprit culprit, string builder)
            => string.Join("\n\n", keys.ConvertAll(key => Fill(key, job, culprit, builder, true)));

        // For a mod's name in a text that goes through the dialog's formatting, where \ and * have
        // a meaning (ModManager escapes them the same way).
        internal static string Escape(string name) => name.Replace("\\", "\\\\").Replace("*", "\\*");

        // formatted: the text goes through the dialog's formatting.
        private static string Fill(string key, Replacement job, Culprit culprit, string builder, bool formatted)
        {
            string mod = culprit.name ?? Lookup("OtherMod");
            string text = Lookup(key).Replace("{PART}", Lookup($"Part.{job.job}"));
            if (key == "Body.Lookalikes")
            {
                var names = new List<string>();
                foreach (Lookalike lookalike in job.lookalikes)
                {
                    string name = DisplayName(lookalike.system.GetType().Assembly);
                    if (!names.Contains(name)) names.Add(name);
                }
                text = text.Replace("{LIST}", Name(string.Join(", ", names)));
            }
            return text
                .Replace("{NAME}", Name(culprit.name ?? Lookup("NoName")))
                .Replace("{MOD}", Name(mod))
                .Replace("{BUILDER}", Name(builder ?? mod));

            string Name(string name) => formatted ? Escape(name) : name;
        }

        private static string Lookup(string name)
        {
            string id = LocaleEN.OtherModsId(name);
            return GameManager.instance.localizationManager.activeDictionary.TryGetValue(id, out string text) ? text : name;
        }
    }
}
