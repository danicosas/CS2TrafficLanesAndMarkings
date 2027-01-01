using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game.Net;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>What the player changed on signs (<see cref="RoadSignEdit"/>) in a
    /// <see cref="CityFile"/>: the junctions as in <see cref="TrafficRules"/>, then
    ///   sign NODE KIND NUMBER dx dz PART [TEXT]       what the sign is known by, which of its texts
    ///                                                 this is, and the text, last because it may have
    ///                                                 spaces in it; <see cref="RoadSignEdit.kHide"/>
    ///                                                 without one hides the sign</summary>
    internal sealed class RoadSignFileKind : ICityFileKind
    {
        private const string kSign = "sign";
        // Before the text.
        private const int kWords = 7;

        private struct Record
        {
            public int node;
            public RoadSignEdit edit;
        }

        public string Key => "roadSigns";
        public int Version => 1;
        public bool TiedToPlace => true;

        public int Collect(CityFileContext context, StringBuilder text)
        {
            EntityManager em = context.em;
            var places = new TrafficRules();
            var records = new StringBuilder();
            int count = 0;
            using (var nodes = context.Find(new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<RoadSignEdit>() }))
            {
                for (int i = 0; i < nodes.Length; i++)
                {
                    int node = places.NodeId(em, nodes[i]);
                    if (node < 0) continue;
                    var edits = em.GetBuffer<RoadSignEdit>(nodes[i], isReadOnly: true);
                    for (int k = 0; k < edits.Length; k++)
                    {
                        RoadSignEdit edit = edits[k];
                        records.Append(kSign).Append(' ').Append(node).Append(' ').Append((int)edit.kind).Append(' ').Append((int)edit.number)
                            .Append(' ').Append(F(edit.heading.x)).Append(' ').Append(F(edit.heading.y)).Append(' ').Append((int)edit.part);
                        if (!edit.text.IsEmpty) records.Append(' ').Append(edit.text.ToString());
                        records.Append('\n');
                        count++;
                    }
                }
            }
            places.AppendPlaces(text);
            text.Append(records);
            return count;
        }

        private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static byte B(string word)
        {
            int value = int.Parse(word, NumberStyles.Integer, CultureInfo.InvariantCulture);
            if (value < 0 || value > byte.MaxValue) throw new FormatException();
            return (byte)value;
        }

        private static float P(string word)
        {
            float value = float.Parse(word, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new FormatException();
            return value;
        }

        public ICityFileEntries Open(CityFileContext context, IReadOnlyList<string> lines)
        {
            var places = new TrafficRules();
            var records = new List<Record>();
            CityFile.ReadLines(lines, line =>
            {
                if (!places.TryReadPlace(line)) records.Add(ReadRecord(line));
            });
            return new Entries(context, places, records);
        }

        private static Record ReadRecord(string line)
        {
            string[] t = line.Split(new[] { ' ' }, kWords + 1);
            if (t[0] != kSign || t.Length < kWords) throw new FormatException();
            byte kind = B(t[2]);
            if (kind == (byte)RoadSignKind.None || kind > (byte)RoadSignKind.Street) throw new FormatException();
            var edit = new RoadSignEdit { kind = (RoadSignKind)kind, number = B(t[3]), heading = new float2(P(t[4]), P(t[5])), part = B(t[6]) };
            if (edit.part != RoadSignEdit.kHide)
            {
                if (t.Length <= kWords) throw new FormatException();
                edit.text.CopyFromTruncated(t[kWords]);
            }
            return new Record { node = int.Parse(t[1], NumberStyles.Integer, CultureInfo.InvariantCulture), edit = edit };
        }

        private sealed class Entries : ICityFileEntries
        {
            private readonly EntityManager _em;
            private readonly TrafficRulesImporter _finder;
            private readonly List<Record> _records;

            public int Count => _records.Count;
            public int Matching { get; }

            public Entries(CityFileContext context, TrafficRules places, List<Record> records)
            {
                _em = context.em;
                _records = records;
                using var nodes = context.FindNodes();
                _finder = new TrafficRulesImporter(context.em, context.prefabs, context.leftHandTraffic, places, nodes);
                for (int i = 0; i < records.Count; i++)
                    if (_finder.NodeOf(records[i].node) != Entity.Null) Matching++;
            }

            public void BeginBatch()
            {
            }

            public bool Apply(int index)
            {
                Record record = _records[index];
                Entity node = _finder.NodeOf(record.node);
                if (node == Entity.Null) return false;
                RoadSignEdit edit = record.edit;
                RoadSignUtils.Write(_em, new RoadSignId { node = node, kind = edit.kind, number = edit.number, heading = edit.heading }, edit.part, edit.text);
                return true;
            }
        }
    }
}
