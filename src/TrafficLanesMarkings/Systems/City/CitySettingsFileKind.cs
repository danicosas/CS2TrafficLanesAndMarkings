using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>The feature switches and policies of the City settings window in a
    /// <see cref="CityFile"/>:
    ///   feature KEY on|off       by the key of its tool (CityFeatures.ToolKey)
    ///   policy KEY VALUE         by its key and as the city saves it (CityPolicies)
    /// </summary>
    internal sealed class CitySettingsFileKind : ICityFileKind
    {
        private const string kFeature = "feature";
        private const string kPolicy = "policy";
        private const string kOn = "on";
        private const string kOff = "off";

        public string Key => "settings";
        public int Version => 1;
        public bool TiedToPlace => false;

        public int Collect(CityFileContext context, StringBuilder text)
        {
            if (!CitySettingsSystem.HasCity) return 0;
            CitySettings settings = CitySettingsSystem.Current;
            for (int i = 0; i < CityFeatures.All.Length; i++)
            {
                text.Append(kFeature).Append(' ').Append(CityFeatures.ToolKey(CityFeatures.All[i]))
                    .Append(' ').Append(settings.IsOn(CityFeatures.All[i]) ? kOn : kOff).Append('\n');
            }
            var policies = CityPolicies.All;
            for (int i = 0; i < policies.Count; i++)
            {
                text.Append(kPolicy).Append(' ').Append(policies[i].key)
                    .Append(' ').Append(settings.GetRaw((int)policies[i].id).ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
            return CityFeatures.All.Length + policies.Count;
        }

        public ICityFileEntries Open(CityFileContext context, IReadOnlyList<string> lines)
        {
            var entries = new Entries();
            CityFile.ReadLines(lines, entries.ReadLine);
            return entries;
        }

        private sealed class Entries : ICityFileEntries
        {
            private readonly List<(bool isFeature, string key, int value)> _values = new List<(bool, string, int)>();

            public int Count => _values.Count;
            public int Matching => _values.Count;

            public void ReadLine(string line)
            {
                string[] t = line.Split(' ');
                if (t[0] == kFeature && (t[2] == kOn || t[2] == kOff)) _values.Add((true, t[1], t[2] == kOn ? 1 : 0));
                else if (t[0] == kPolicy) _values.Add((false, t[1], int.Parse(t[2], NumberStyles.Integer, CultureInfo.InvariantCulture)));
                else throw new FormatException();
            }

            public void BeginBatch()
            {
            }

            // Skipped is only what a newer version of the mod has and this one does not know.
            public bool Apply(int index)
            {
                var (isFeature, key, value) = _values[index];
                if (isFeature)
                {
                    if (!CityFeatures.TryGetFeature(key, out Feature feature)) return false;
                    CitySettingsSystem.SetFeature(feature, value != 0);
                    return true;
                }
                PolicyDefinition definition = CityPolicies.Find(key);
                if (definition == null) return false;
                CitySettingsSystem.SetPolicy(definition.id, value);
                return true;
            }
        }
    }
}
