using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Colossal.Logging;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// Reads the patches other mods put on a method of TLM's with Harmony, and can take one off
    /// again. TLM neither ships nor references Harmony and patches nothing: the game has none, so
    /// a patch can only exist when another mod brought its own 0Harmony.dll. Everything here goes
    /// through that copy, by reflection. No copy loaded: nobody patched anything.
    ///
    /// The game's mod manager loads one 0Harmony for all mods, but a mod can load its own copy by
    /// hand. Two copies do not reliably see each other's patches (tried with two copies of 2.2.2
    /// on Mono: they did not), so every loaded copy is asked.
    /// </summary>
    internal static class ForeignPatches
    {
        private static readonly ILog log = Mod.log;

        internal struct Patch
        {
            /// <summary>The id the other mod gave its Harmony instance.</summary>
            public string owner;
            /// <summary>The other mod's method.</summary>
            public MethodInfo method;
            /// <summary>It can keep TLM's method from running: a prefix that returns a bool or
            /// writes __runOriginal, or a transpiler, which rewrites the method. A prefix that
            /// only looks (a profiler) cannot, and neither can a postfix or a finalizer: they
            /// run after the method.</summary>
            public bool canStop;
        }

        // The members used of one loaded 0Harmony.
        private sealed class HarmonyCopy
        {
            public Assembly assembly;
            public MethodInfo getPatchInfo;     // static Patches Harmony.GetPatchInfo(MethodBase)
            public FieldInfo prefixes;          // Patches.Prefixes, .Transpilers
            public FieldInfo transpilers;
            public FieldInfo owner;             // Patch.owner
            public PropertyInfo patchMethod;    // Patch.PatchMethod
            public ConstructorInfo create;      // Harmony(string id)
            public MethodInfo unpatch;          // void Harmony.Unpatch(MethodBase, MethodInfo)
        }

        private const string kHarmonyAssembly = "0Harmony";
        private const string kHarmonyId = "TrafficLanesMarkings";

        private static readonly List<HarmonyCopy> s_Copies = new List<HarmonyCopy>();
        private static readonly object[] s_OneArgument = new object[1];
        private static bool s_Failed;

        /// <summary>Looks for loaded copies of Harmony. Walks every loaded assembly, so it is for
        /// the moments when mods have just loaded or a city is about to, not for every scan.</summary>
        public static void FindHarmony()
        {
            if (s_Failed) return;
            try
            {
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetName().Name != kHarmonyAssembly || IsKnown(assembly)) continue;
                    s_Copies.Add(Resolve(assembly));
                    log.Info($"mod check: Harmony {assembly.GetName().Version} is loaded by another mod; watching for patches on TLM's own systems");
                }
            }
            catch (Exception e)
            {
                Fail(e, "read Harmony's patches");
            }
        }

        /// <summary>Adds the patches of other mods on <paramref name="method"/> to
        /// <paramref name="result"/>.</summary>
        public static void Read(MethodBase method, List<Patch> result)
        {
            if (s_Failed) return;
            try
            {
                for (int i = 0; i < s_Copies.Count; i++)
                {
                    HarmonyCopy copy = s_Copies[i];
                    s_OneArgument[0] = method;
                    object info = copy.getPatchInfo.Invoke(null, s_OneArgument);
                    if (info == null) continue;
                    Add(copy, (IEnumerable)copy.prefixes.GetValue(info), false, result);
                    Add(copy, (IEnumerable)copy.transpilers.GetValue(info), true, result);
                }
            }
            catch (Exception e)
            {
                result.Clear();
                Fail(e, "read Harmony's patches");
            }
        }

        /// <summary>Takes another mod's patch off <paramref name="method"/>, which must be a
        /// method of TLM's own. True when it is gone.</summary>
        public static bool Remove(MethodBase method, Patch patch)
        {
            if (s_Failed || method.DeclaringType.Assembly != typeof(ForeignPatches).Assembly) return false;
            Exception error = null;
            for (int i = 0; i < s_Copies.Count; i++)
            {
                // A copy that fails here leaves the patch as it was: Harmony writes its table
                // last. The next copy may still manage.
                try
                {
                    HarmonyCopy copy = s_Copies[i];
                    s_OneArgument[0] = method;
                    if (copy.getPatchInfo.Invoke(null, s_OneArgument) == null) continue;
                    object harmony = copy.create.Invoke(new object[] { kHarmonyId });
                    copy.unpatch.Invoke(harmony, new object[] { method, patch.method });
                }
                catch (Exception e)
                {
                    error = e;
                    continue;
                }
                var left = new List<Patch>();
                Read(method, left);
                if (!s_Failed && !left.Exists(p => p.method == patch.method)) return true;
            }
            Fail(error ?? new InvalidOperationException("the patch is still there"), "take another mod's patch off TLM's own system");
            return false;
        }

        private static void Add(HarmonyCopy copy, IEnumerable patches, bool transpilers, List<Patch> result)
        {
            foreach (object patch in patches)
            {
                var method = (MethodInfo)copy.patchMethod.GetValue(patch);
                if (result.Exists(p => p.method == method)) continue;
                result.Add(new Patch
                {
                    owner = (string)copy.owner.GetValue(patch),
                    method = method,
                    canStop = transpilers || CanSkip(method),
                });
            }
        }

        private static bool CanSkip(MethodInfo prefix)
        {
            if (prefix.ReturnType == typeof(bool)) return true;
            foreach (ParameterInfo parameter in prefix.GetParameters())
            {
                if (parameter.Name == "__runOriginal" && parameter.ParameterType.IsByRef) return true;
            }
            return false;
        }

        private static bool IsKnown(Assembly assembly)
        {
            for (int i = 0; i < s_Copies.Count; i++)
            {
                if (s_Copies[i].assembly == assembly) return true;
            }
            return false;
        }

        private static HarmonyCopy Resolve(Assembly assembly)
        {
            Type harmony = assembly.GetType("HarmonyLib.Harmony", true);
            Type patches = assembly.GetType("HarmonyLib.Patches", true);
            Type patch = assembly.GetType("HarmonyLib.Patch", true);
            return new HarmonyCopy
            {
                assembly = assembly,
                getPatchInfo = Found(harmony.GetMethod("GetPatchInfo", new[] { typeof(MethodBase) }), "Harmony.GetPatchInfo"),
                prefixes = Found(patches.GetField("Prefixes"), "Patches.Prefixes"),
                transpilers = Found(patches.GetField("Transpilers"), "Patches.Transpilers"),
                owner = Found(patch.GetField("owner"), "Patch.owner"),
                patchMethod = Found(patch.GetProperty("PatchMethod"), "Patch.PatchMethod"),
                create = Found(harmony.GetConstructor(new[] { typeof(string) }), "Harmony(string)"),
                unpatch = Found(harmony.GetMethod("Unpatch", new[] { typeof(MethodBase), typeof(MethodInfo) }), "Harmony.Unpatch"),
            };
        }

        private static T Found<T>(T member, string name) where T : MemberInfo
            => member ?? throw new MissingMemberException($"{name} not found");

        // One line, once: the patch tripwire is off for the rest of the session.
        private static void Fail(Exception e, string what)
        {
            s_Failed = true;
            if (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
            log.Warn($"mod check: could not {what}; patches on TLM's own systems are no longer watched this session. {e.GetType().Name}: {e.Message}");
        }
    }
}
