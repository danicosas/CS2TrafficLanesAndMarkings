using System.Collections.Generic;
using System.Text;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>One or more <see cref="RuleKind"/>s of the traffic tools in a
    /// <see cref="CityFile"/>: the records of <see cref="TrafficRules"/>, put on the city by
    /// <see cref="TrafficRulesImporter"/>, which goes through the tools' own utilities. What a
    /// junction or road has of the same kind goes when the file has any for it.</summary>
    internal sealed class TrafficRuleFileKind : ICityFileKind
    {
        public string Key { get; }
        public int Version => TrafficRules.kFileVersion;
        public bool TiedToPlace => true;
        public RuleKind[] Rules { get; }

        public TrafficRuleFileKind(string key, params RuleKind[] rules)
        {
            Key = key;
            Rules = rules;
        }

        public int Collect(CityFileContext context, StringBuilder text)
        {
            TrafficRules part = context.Rules.Select(Rules);
            part.AppendRecords(text);
            return part.rules.Count;
        }

        public ICityFileEntries Open(CityFileContext context, IReadOnlyList<string> lines)
        {
            var data = new TrafficRules();
            CityFile.ReadLines(lines, data.ReadLine);
            return new Entries(context, data);
        }

        private sealed class Entries : ICityFileEntries
        {
            private readonly TrafficRulesImporter _importer;

            public int Count { get; }
            public int Matching { get; }

            public Entries(CityFileContext context, TrafficRules data)
            {
                using var nodes = context.FindNodes();
                _importer = new TrafficRulesImporter(context.em, context.prefabs, context.leftHandTraffic, data, nodes, replace: true);
                Count = data.rules.Count;
                for (int i = 0; i < Count; i++)
                    if (_importer.IsMatched(i)) Matching++;
            }

            public void BeginBatch() => _importer.BeginBatch();

            public bool Apply(int index) => _importer.Apply(index);
        }
    }
}
