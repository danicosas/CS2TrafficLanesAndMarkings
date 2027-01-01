using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Colossal.IO.AssetDatabase;
using Game;
using Game.Net;
using Game.SceneFlow;
using Unity.Entities;
using UnityEngine;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// The watchdog: notices when another mod switches off, patches or doubles one of the
    /// systems TLM replaced, puts it right in the same call, and has the player told.
    ///
    /// Every frame (<see cref="CheckSwitches"/>): TLM's copy is off although TLM wants it on; the
    /// game's own system is on again; another mod's replacement is on. Once a second and at each
    /// load (<see cref="CheckPatches"/>): another mod patched the copy's OnUpdate.
    ///
    /// What is done about it is <see cref="Resolve"/>, and always leaves exactly one system
    /// doing the job. The player's choice decides which one.
    /// </summary>
    public static partial class ModConflicts
    {
        private enum Tripwire
        {
            /// <summary>TLM's copy is off, and TLM did not do it.</summary>
            SwitchedOff,
            /// <summary>The game's own system is on again next to TLM's copy.</summary>
            GameBack,
            /// <summary>Another mod's replacement runs next to TLM's copy.</summary>
            SecondBuilder,
            /// <summary>Another mod's patch can keep TLM's copy from running.</summary>
            Patched,
        }

        private enum Outcome
        {
            /// <summary>Someone else does the job; TLM's copy is off and its tools are blocked.</summary>
            StoodDown,
            /// <summary>Nobody else does the job, so TLM's copy runs.</summary>
            KeptOn,
            /// <summary>The player chose TLM: its copy runs and the others were switched off.</summary>
            TookOver,
        }

        /// <summary>A system of another mod whose name ends like one TLM replaces.</summary>
        private sealed class Lookalike
        {
            public ComponentSystemBase system;
            /// <summary>Registered in the phase where the game runs its own.</summary>
            public bool inPhase;
            /// <summary>Known to do the job, or in the phase and made of the same parts as the
            /// game's system. Only these are acted on.</summary>
            public bool isBuilder;
        }

        private struct KnownBuilder
        {
            public string assembly;
            public string type;
            public Type replaces;
        }

        // Lane builders of other mods, by assembly and full type name.
        //   Traffic [V]: Systems/Traffic_LaneSystem.cs, registered before LaneSystem in Mod.cs.
        //   Town Road Lane [V]: Mod.cs, registered in Modification4B. Always switched off.
        //   Traffic Lights Enhancement [V]: as Traffic's Mod.cs finds it (TLECompatibilityFix).
        private static readonly KnownBuilder[] kKnownBuilders =
        {
            new KnownBuilder { assembly = "Traffic", type = "Traffic.Systems.TrafficLaneSystem", replaces = typeof(LaneSystem) },
            new KnownBuilder { assembly = kTownRoadLane, type = "TownRoadLane.Systems.Emission.CustomSecondaryLaneSystem", replaces = typeof(SecondaryLaneSystem) },
            new KnownBuilder { assembly = "C2VM.CommonLibraries.LaneSystem", type = "Game.Net.C2VMPatchedLaneSystem", replaces = typeof(LaneSystem) },
        };

        private static readonly HashSet<string> s_Reported = new HashSet<string>();
        private static readonly List<ForeignPatches.Patch> s_Patches = new List<ForeignPatches.Patch>();
        private static World s_World;
        private static GameObject s_Watchdog;
        private static int s_SystemCount;
        private static bool s_ModsLoaded;
        private static bool s_Failed;

        /// <summary>Starts the watchdog. On a hidden object of its own and not a system, so it is
        /// not among the systems other mods can look through.</summary>
        public static void StartWatching(World world)
        {
            s_World = world;
            s_Watchdog = new GameObject("TrafficLanesMarkings.ModWatchdog") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(s_Watchdog);
            s_Watchdog.AddComponent<ModWatchdog>();
        }

        public static void StopWatching()
        {
            s_World = null;
            if (s_Watchdog != null) UnityEngine.Object.Destroy(s_Watchdog);
            s_Watchdog = null;
        }

        /// <summary>One look. <paramref name="patches"/>: the slower checks as well.
        /// <paramref name="atLoad"/>: a moment of a load that matters; everything is looked up
        /// afresh, and mods that were still loading at the start are there by now.</summary>
        internal static void Watch(bool patches, bool atLoad = false)
        {
            if (s_Failed || s_World == null || !s_World.IsCreated) return;
            try
            {
                if (atLoad || !s_ModsLoaded)
                {
                    // Nothing is judged before every mod has loaded: until then a mod may be
                    // halfway through setting up its systems. ModManager loads them in one call.
                    if (!atLoad && !GameManager.instance.modManager.isInitialized) return;
                    s_ModsLoaded = true;
                    FindLookalikes();
                    ForeignPatches.FindHarmony();
                }
                StandDownTownRoadLane();
                SettleCarNavigation();
                CheckSwitches();
                if (patches) CheckPatches();
                SettleLights();
                FollowLightsChoice();
                SettleShapes();
                FollowShapesChoice();
                ShowNextChoice();
            }
            catch (Exception e)
            {
                // Once: an error here would come back every frame.
                s_Failed = true;
                log.Error(e, "mod check: the watchdog failed and is off for this session");
            }
        }

        /// <summary>Every frame. A few bool reads per replaced system and one comparison of the
        /// number of systems; allocates only when that number changed or something is wrong.</summary>
        private static void CheckSwitches()
        {
            if (s_World.Systems.Count != s_SystemCount) FindLookalikes();
            for (int i = 0; i < s_Jobs.Count; i++)
            {
                Replacement job = s_Jobs[i];
                if (!job.claimed)
                {
                    if (!job.leftReported) ReportLeft(job);
                    continue;
                }
                if (!job.intended || !HasCopy(job)) continue;
                if (!job.copy.Enabled)
                {
                    Resolve(job, Tripwire.SwitchedOff, LikelyCulprit(job));
                    continue;
                }
                if (job.vanilla.Enabled)
                {
                    Resolve(job, Tripwire.GameBack, default);
                    continue;
                }
                for (int j = 0; j < job.lookalikes.Count; j++)
                {
                    Lookalike rival = job.lookalikes[j];
                    if (!rival.isBuilder || !rival.system.Enabled) continue;
                    Resolve(job, Tripwire.SecondBuilder, new Culprit { name = DisplayName(rival.system.GetType().Assembly), certain = true });
                    break;
                }
            }
        }

        /// <summary>Once a second and at each load: patches on the copies' OnUpdate, and a job
        /// TLM handed over that nobody does any more.</summary>
        private static void CheckPatches()
        {
            for (int i = 0; i < s_Jobs.Count; i++)
            {
                Replacement job = s_Jobs[i];
                if (!job.claimed || !HasCopy(job)) continue;
                if (!job.intended)
                {
                    if (FindBuilder(job, true) == null) TakeBack(job);
                    continue;
                }
                s_Patches.Clear();
                ForeignPatches.Read(job.update, s_Patches);
                for (int j = 0; j < s_Patches.Count; j++)
                {
                    ForeignPatches.Patch patch = s_Patches[j];
                    Assembly assembly = patch.method.DeclaringType?.Assembly;
                    if (s_Reported.Add($"patch {job.custom.Name} {patch.owner} {patch.method.Name}"))
                        log.Warn($"mod check: '{patch.owner}' ({assembly?.GetName().Name}) patched {job.custom.Name}.OnUpdate with {patch.method.DeclaringType?.FullName}.{patch.method.Name}; it can keep it from running: {patch.canStop}");
                    if (!patch.canStop) continue;
                    Resolve(job, Tripwire.Patched, new Culprit { name = assembly != null ? DisplayName(assembly) : patch.owner, certain = true });
                    break;
                }
            }
        }

        private static bool HasCopy(Replacement job)
        {
            if (job.copy != null) return true;
            job.copy = s_World.GetExistingSystemManaged(job.custom);
            job.update = job.custom.GetMethod("OnUpdate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            return job.copy != null;
        }

        /// <summary>Puts the job right, in this call, so that exactly one system does it, then
        /// reports. "TLM builds them": TLM's. Otherwise TLM does not fight: whoever else does the
        /// job keeps it, and only when nobody does is TLM's copy put back to work.</summary>
        private static void Resolve(Replacement job, Tripwire tripwire, Culprit culprit)
        {
            // Town Road Lane never keeps the job, and the player is told in a message of its own.
            // Anything else that is wrong is put right below.
            if (SwitchOffTownRoadLane(job) && job.copy.Enabled && FindBuilder(job, false) == null) return;
            bool switchedOff = tripwire == Tripwire.SwitchedOff;
            bool patchLeft = false;
            string builder = null;
            Outcome outcome;
            // The others off first, then TLM's on: never two. One that will not go off keeps the job.
            bool takeOver = TlmBuildsLanes && SwitchOffOthers(job, switchedOff, ref builder);
            ComponentSystemBase other = FindBuilder(job, switchedOff);
            if (takeOver)
            {
                outcome = Outcome.TookOver;
                if (tripwire == Tripwire.Patched) patchLeft = !RemovePatches(job);
                if (!job.copy.Enabled) job.copy.Enabled = true;
            }
            else if (other != null)
            {
                outcome = Outcome.StoodDown;
                job.intended = false;
                if (job.copy.Enabled) job.copy.Enabled = false;
                // Another mod's replacement and the game's own next to each other is two as well.
                if (other != job.vanilla)
                {
                    builder = DisplayName(other.GetType().Assembly);
                    if (job.vanilla.Enabled) job.vanilla.Enabled = false;
                }
                Block(job.toolKeys);
            }
            else
            {
                outcome = Outcome.KeptOn;
                if (tripwire == Tripwire.Patched) patchLeft = !RemovePatches(job);
                if (!job.copy.Enabled) job.copy.Enabled = true;
            }

            if (!s_Reported.Add($"{tripwire} {job.custom.Name} {culprit.name}")) return;
            string mod = culprit.name == null ? "unknown" : culprit.certain ? culprit.name : $"most likely {culprit.name}";
            log.Warn($"mod check: {tripwire} on {job.custom.Name}, by: {mod}. The player's choice: {Choice}. Result: {outcome}{(patchLeft ? ", the patch could not be removed" : "")}");
            Tell(job, tripwire, culprit, outcome, builder, patchLeft);
        }

        // False when one of them is still on afterwards (something keeps it from being switched off).
        private static bool SwitchOffOthers(Replacement job, bool switchedOff, ref string builder)
        {
            for (ComponentSystemBase other = FindBuilder(job, switchedOff); other != null; other = FindBuilder(job, switchedOff))
            {
                other.Enabled = false;
                if (other.Enabled) return false;
                if (other != job.vanilla) builder = DisplayName(other.GetType().Assembly);
                if (s_Reported.Add($"stood down {other.GetType().FullName}"))
                    log.Info($"[TLM] User selected TLM priority: stood down conflicting system {other.GetType().FullName}.");
            }
            return true;
        }

        /// <summary>The enabled system, other than TLM's, that does the job; null when there is
        /// none. Another mod's comes before the game's. Right after TLM's copy was switched off, a
        /// mod's system that has the name and the phase counts as well: why else switch TLM's
        /// off. At any other time that is not proof enough.</summary>
        private static ComponentSystemBase FindBuilder(Replacement job, bool switchedOff)
        {
            for (int i = 0; i < job.lookalikes.Count; i++)
            {
                Lookalike lookalike = job.lookalikes[i];
                if ((lookalike.isBuilder || (switchedOff && lookalike.inPhase)) && lookalike.system.Enabled) return lookalike.system;
            }
            return job.vanilla.Enabled ? job.vanilla : null;
        }

        /// <summary>The name of the mod that does a job TLM does not do; empty when it is the game's
        /// own system. A proven builder or the game's system comes first, then the mod the job was
        /// left to; one that only has the name and the phase (<see cref="FindBuilder"/>) is the
        /// last guess.</summary>
        public static string OtherBuilder(Job which)
        {
            for (int i = 0; i < s_Jobs.Count; i++)
            {
                Replacement job = s_Jobs[i];
                if (job.job != which) continue;
                ComponentSystemBase other = FindBuilder(job, false);
                if (other == job.vanilla) return "";
                if (other == null && job.leftTo != null) return job.leftTo;
                other ??= FindBuilder(job, true);
                return other != null ? DisplayName(other.GetType().Assembly) : Lookup("OtherMod");
            }
            // Never claimed: a hidden setting leaves it to the game, or to the known mod that
            // builds the lanes itself.
            return which == Job.Lanes && StopLaneSystem ? s_LaneModName : "";
        }

        // TLM stood down for a system that is off now as well.
        private static void TakeBack(Replacement job)
        {
            job.intended = true;
            job.copy.Enabled = true;
            Unblock(job.toolKeys);
            log.Warn($"mod check: nothing does the job of {job.custom.Name} any more; switched on again, with its tools");
        }

        // Only those that can keep the copy from running, and only on TLM's own OnUpdate.
        private static bool RemovePatches(Replacement job)
        {
            bool all = true;
            for (int i = 0; i < s_Patches.Count; i++)
            {
                if (s_Patches[i].canStop && !ForeignPatches.Remove(job.update, s_Patches[i])) all = false;
            }
            return all;
        }

        /// <summary>Who switched TLM's copy off cannot be known: Enabled keeps no record. A mod
        /// that does the same job is the likely one: its system runs right now, or it is a known
        /// one and installed.</summary>
        private static Culprit LikelyCulprit(Replacement job)
        {
            ComponentSystemBase other = FindBuilder(job, true);
            if (other != null && other != job.vanilla) return new Culprit { name = DisplayName(other.GetType().Assembly) };
            foreach (var info in GameManager.instance.modManager)
            {
                if (info.asset == null || !info.isLoaded) continue;
                for (int i = 0; i < kKnownBuilders.Length; i++)
                {
                    // Switched off by TLM itself: not a suspect.
                    if (kKnownBuilders[i].assembly == kTownRoadLane) continue;
                    if (kKnownBuilders[i].replaces == job.vanilla.GetType() && info.asset.name == kKnownBuilders[i].assembly)
                        return new Culprit { name = DisplayName(info.asset) };
                }
            }
            return default;
        }

        /// <summary>Lists, per job, the systems of other mods whose name ends like the game's
        /// system. Walks every system, so only when their number changed.</summary>
        private static void FindLookalikes()
        {
            s_SystemCount = s_World.Systems.Count;
            for (int i = 0; i < s_Jobs.Count; i++) s_Jobs[i].lookalikes.Clear();
            foreach (ComponentSystemBase system in s_World.Systems)
            {
                Type type = system.GetType();
                if (type.Assembly == typeof(ModConflicts).Assembly || type.Assembly == typeof(GameSystemBase).Assembly) continue;
                // The longest name the type's name ends with: "...SecondaryLaneSystem" is about
                // SecondaryLaneSystem, not LaneSystem.
                Replacement match = null;
                for (int i = 0; i < s_Jobs.Count; i++)
                {
                    string vanillaName = s_Jobs[i].vanilla.GetType().Name;
                    if (type.Name.EndsWith(vanillaName, StringComparison.OrdinalIgnoreCase)
                        && (match == null || vanillaName.Length > match.vanilla.GetType().Name.Length))
                        match = s_Jobs[i];
                }
                if (match == null) continue;
                bool inPhase = IsRegisteredIn(system, match.phase);
                match.lookalikes.Add(new Lookalike
                {
                    system = system,
                    inPhase = inPhase,
                    isBuilder = IsKnownBuilder(type, match.vanilla.GetType()) || (inPhase && HasPartsOf(type, match.vanilla.GetType())),
                });
            }
        }

        private static bool IsKnownBuilder(Type type, Type vanilla)
        {
            for (int i = 0; i < kKnownBuilders.Length; i++)
            {
                if (kKnownBuilders[i].replaces == vanilla && kKnownBuilders[i].type == type.FullName
                    && kKnownBuilders[i].assembly == type.Assembly.GetName().Name) return true;
            }
            return false;
        }

        // A replacement starts as a copy of the game's system and keeps its jobs and helper
        // structs (Traffic's has 11 of LaneSystem's 12). A system that only adds something to
        // lanes, "BikeLaneSystem" say, can share the name and the phase but not these.
        private static bool HasPartsOf(Type type, Type vanilla)
        {
            int parts = 0, shared = 0;
            foreach (Type part in vanilla.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (part.Name == "TypeHandle" || part.Name.StartsWith("<", StringComparison.Ordinal)) continue;
                parts++;
                if (type.GetNestedType(part.Name, BindingFlags.Public | BindingFlags.NonPublic) != null) shared++;
            }
            return parts > 0 && shared * 2 >= parts;
        }

        /// <summary>Whether the system is registered in the phase. UpdateSystem has no way to ask;
        /// this reads its two private lists: the systems registered by themselves, and those tied
        /// before or after another one.</summary>
        private static bool IsRegisteredIn(ComponentSystemBase system, SystemUpdatePhase phase)
        {
            try
            {
                const BindingFlags kPrivate = BindingFlags.Instance | BindingFlags.NonPublic;
                Type entry = typeof(UpdateSystem).GetNestedType("SystemData", BindingFlags.NonPublic);
                FieldInfo entryPhase = entry.GetField("m_Phase");
                FieldInfo entrySystem = entry.GetField("m_System");
                UpdateSystem updates = s_World.GetExistingSystemManaged<UpdateSystem>();
                if (Contains((IList)typeof(UpdateSystem).GetField("m_Systems", kPrivate).GetValue(updates))) return true;
                foreach (IList tied in ((IDictionary)typeof(UpdateSystem).GetField("m_RefMap", kPrivate).GetValue(updates)).Values)
                {
                    if (Contains(tied)) return true;
                }

                bool Contains(IList entries)
                {
                    foreach (object item in entries)
                    {
                        if (entrySystem.GetValue(item) == system && (SystemUpdatePhase)entryPhase.GetValue(item) == phase) return true;
                    }
                    return false;
                }
            }
            catch (Exception e)
            {
                if (s_Reported.Add("phases")) log.Warn($"mod check: cannot read which phase a system runs in, going by known mods only: {e.GetType().Name}: {e.Message}");
            }
            return false;
        }

        /// <summary>The name players know the mod by, where the mod manager has one (the store
        /// name of a subscribed mod), else the assembly's.</summary>
        private static string DisplayName(Assembly assembly)
            => GameManager.instance.modManager.TryGetExecutableAsset(assembly, out ExecutableAsset asset) ? DisplayName(asset) : assembly.GetName().Name;

        private static string DisplayName(ExecutableAsset asset)
        {
            string name = null;
            try { name = asset.GetMeta().displayName; }
            catch (Exception e) { log.Warn($"mod check: no display name for {asset.name}: {e.Message}"); }
            return string.IsNullOrEmpty(name) ? asset.name : name;
        }
    }

    /// <summary>
    /// Runs the watchdog of <see cref="ModConflicts"/>. Update and not LateUpdate, and before
    /// every other script: the game builds lanes in GameManager.Update and runs the simulation in
    /// its LateUpdate, so this is the last moment before lanes are built, after everything the
    /// previous frame did (its simulation, its UI clicks).
    /// </summary>
    [DefaultExecutionOrder(-32000)]
    internal sealed class ModWatchdog : MonoBehaviour
    {
        private float _nextPatchCheck;

        private void Update()
        {
            bool patches = Time.unscaledTime >= _nextPatchCheck;
            if (patches) _nextPatchCheck = Time.unscaledTime + 1f;
            ModConflicts.Watch(patches);
        }
    }
}
