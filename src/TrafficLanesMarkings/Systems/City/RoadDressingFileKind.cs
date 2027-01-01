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
    /// <summary>What the roads are dressed with (<see cref="RoadDressing"/>) in a
    /// <see cref="CityFile"/>, one entry per road and kind: the junctions and roads as in
    /// <see cref="TrafficRules"/>, then
    ///   streetlights EDGE SIDE METRES [TYPE NAME]     a <see cref="StreetlightSide"/>, the distance,
    ///                                                 and the model: its prefab's type and name, the
    ///                                                 name last because it may have spaces in it;
    ///                                                 without them the model of the road type
    ///   edging EDGE SIDE TYPE NAME                    a guardrail or fence on one side, 1 for left,
    ///                                                 2 for right (since version 2, as the rest)
    ///   barrier EDGE SIDES                            the game's sound barriers, <see cref="RoadSides"/>
    ///   wires EDGE PARTS                              what is hidden, <see cref="OverheadParts"/>
    ///   pillar node|road ID PART INDEX REMOVED x y z dx dz ACROSS ALONG [TYPE NAME]
    ///                                                 a changed bridge pillar of a junction or road:
    ///                                                 its <see cref="PillarPart"/> and number, 1 if it
    ///                                                 was deleted, where the game puts it, the way the
    ///                                                 deck runs there, the metres it was moved to the
    ///                                                 right and forward, and its model if it has another
    /// One in the file takes the place of the one the road has. One whose model is not installed is
    /// set all the same and waits for it, as in a saved city.</summary>
    internal sealed class RoadDressingFileKind : ICityFileKind
    {
        private const string kStreetlights = "streetlights";
        private const string kEdging = "edging";
        private const string kBarrier = "barrier";
        private const string kWires = "wires";
        private const string kPillar = "pillar";
        private const string kNode = "node";
        private const string kRoad = "road";

        // The words of a pillar's line before its model.
        private const int kPillarWords = 13;

        /// <summary>One line: something for a road, or for the node a pillar belongs to.</summary>
        private struct Record
        {
            /// <summary>Index of the road, or of the node with <see cref="atNode"/>.</summary>
            public int place;
            public bool atNode;
            /// <summary>For a sound barrier only its side counts.</summary>
            public bool isBarrier;
            public RoadDressing dressing;
        }

        public string Key => "dressing";
        public int Version => 2;
        public bool TiedToPlace => true;

        public int Collect(CityFileContext context, StringBuilder text)
        {
            EntityManager em = context.em;
            var places = new TrafficRules();
            var records = new StringBuilder();
            int count = 0;
            using (var edges = context.Find(new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<RoadDressing>() }))
                for (int i = 0; i < edges.Length; i++) count += CollectEntries(em, edges[i], places.EdgeId(em, context.prefabs, edges[i]), atNode: false, records);
            using (var nodes = context.Find(new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<RoadDressing>() }))
                for (int i = 0; i < nodes.Length; i++) count += CollectEntries(em, nodes[i], places.NodeId(em, nodes[i]), atNode: true, records);
            using (var edges = context.Find(new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<Upgraded>() }))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    RoadSides sides = SoundBarriers.Get(em, edges[i]);
                    int edgeId = sides == RoadSides.None ? -1 : places.EdgeId(em, context.prefabs, edges[i]);
                    if (edgeId < 0) continue;
                    records.Append(kBarrier).Append(' ').Append(edgeId).Append(' ').Append((int)sides).Append('\n');
                    count++;
                }
            }
            places.AppendPlaces(text);
            text.Append(records);
            return count;
        }

        private static int CollectEntries(EntityManager em, Entity owner, int id, bool atNode, StringBuilder records)
        {
            if (id < 0) return 0;
            int count = 0;
            var entries = em.GetBuffer<RoadDressing>(owner, isReadOnly: true);
            for (int i = 0; i < entries.Length; i++)
            {
                RoadDressing entry = entries[i];
                switch (entry.kind)
                {
                    case RoadDressingKind.Streetlights:
                        records.Append(kStreetlights).Append(' ').Append(id).Append(' ').Append((int)entry.side).Append(' ').Append(F(entry.spacing));
                        break;
                    case RoadDressingKind.Edging when entry.HasModel:
                        records.Append(kEdging).Append(' ').Append(id).Append(' ').Append((int)entry.side);
                        break;
                    case RoadDressingKind.Wires:
                        records.Append(kWires).Append(' ').Append(id).Append(' ').Append((int)entry.side);
                        break;
                    case RoadDressingKind.Pillar:
                        records.Append(kPillar).Append(' ').Append(atNode ? kNode : kRoad).Append(' ').Append(id).Append(' ').Append((int)entry.part)
                            .Append(' ').Append((int)entry.index).Append(' ').Append(entry.Removed ? 1 : 0);
                        TrafficRules.Add(records, entry.place).Append(' ').Append(F(entry.heading.x)).Append(' ').Append(F(entry.heading.y))
                            .Append(' ').Append(F(entry.nudge.x)).Append(' ').Append(F(entry.nudge.y));
                        break;
                    default: continue;
                }
                if (entry.HasModel) records.Append(' ').Append(entry.modelType.ToString()).Append(' ').Append(entry.modelName.ToString());
                records.Append('\n');
                count++;
            }
            return count;
        }

        private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static int I(string word) => int.Parse(word, NumberStyles.Integer, CultureInfo.InvariantCulture);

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
            switch (line.Substring(0, Math.Max(0, line.IndexOf(' '))))
            {
                case kStreetlights:
                {
                    string[] t = Words(line, 4);
                    int side = I(t[2]);
                    float spacing = P(t[3]);
                    if (side < 0 || side > (int)StreetlightSide.Median || !(spacing > 0f)) throw new FormatException();
                    var lights = new RoadDressing
                    {
                        kind = RoadDressingKind.Streetlights,
                        side = (byte)side,
                        spacing = math.clamp(spacing, RoadDressingUtils.kMinSpacing, RoadDressingUtils.kMaxSpacing),
                    };
                    ReadModel(t, 4, ref lights);
                    return new Record { place = I(t[1]), dressing = lights };
                }
                case kEdging:
                {
                    string[] t = Words(line, 3);
                    var edging = new RoadDressing { kind = RoadDressingKind.Edging, side = ReadFlags(t[2], (int)RoadSides.Right) };
                    ReadModel(t, 3, ref edging);
                    if (!edging.HasModel) throw new FormatException();
                    return new Record { place = I(t[1]), dressing = edging };
                }
                case kBarrier:
                {
                    string[] t = Words(line, 3);
                    return new Record { place = I(t[1]), isBarrier = true, dressing = new RoadDressing { side = ReadFlags(t[2], (int)RoadSides.Both) } };
                }
                case kWires:
                {
                    string[] t = Words(line, 3);
                    var wires = new RoadDressing { kind = RoadDressingKind.Wires, side = ReadFlags(t[2], (int)(OverheadParts.Wires | OverheadParts.Poles)) };
                    return new Record { place = I(t[1]), dressing = wires };
                }
                case kPillar:
                {
                    string[] t = Words(line, kPillarWords);
                    if (t.Length < kPillarWords || (t[1] != kNode && t[1] != kRoad)) throw new FormatException();
                    int part = I(t[3]);
                    if (part <= (int)PillarPart.None || part > (int)PillarPart.Base) throw new FormatException();
                    float3 place = new float3(P(t[6]), P(t[7]), P(t[8]));
                    var pillar = new RoadDressing
                    {
                        kind = RoadDressingKind.Pillar,
                        part = (PillarPart)part,
                        index = (ushort)math.clamp(I(t[4]), 0, ushort.MaxValue),
                        side = I(t[5]) != 0 ? RoadDressing.kRemoved : (byte)0,
                        place = place,
                        stands = place,
                        heading = new float2(P(t[9]), P(t[10])),
                        nudge = new float2(P(t[11]), P(t[12])),
                    };
                    ReadModel(t, kPillarWords, ref pillar);
                    return new Record { place = I(t[2]), atNode = t[1] == kNode, dressing = pillar };
                }
                default: throw new FormatException();
            }
        }

        /// <summary>The words of a line; everything from the model on, which begins after
        /// <paramref name="before"/> of them, is its type and its name.</summary>
        private static string[] Words(string line, int before) => line.Split(new[] { ' ' }, before + 2);

        private static byte ReadFlags(string word, int max)
        {
            int value = I(word);
            if (value <= 0 || value > max) throw new FormatException();
            return (byte)value;
        }

        private static void ReadModel(string[] words, int at, ref RoadDressing dressing)
        {
            if (words.Length <= at) return;
            if (words.Length != at + 2) throw new FormatException();
            dressing.modelType.CopyFromTruncated(words[at]);
            dressing.modelName.CopyFromTruncated(words[at + 1]);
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
                    if (OwnerOf(records[i]) != Entity.Null) Matching++;
            }

            private Entity OwnerOf(in Record record) => record.atNode ? _finder.NodeOf(record.place) : _finder.EdgeOf(record.place);

            public void BeginBatch()
            {
            }

            public bool Apply(int index)
            {
                Record record = _records[index];
                Entity owner = OwnerOf(record);
                if (owner == Entity.Null) return false;
                RoadDressing dressing = record.dressing;
                // The calls below return false only when the road has it already.
                if (record.isBarrier)
                {
                    var sides = (RoadSides)dressing.side;
                    if (RoadDressingUtils.GetChangeRefusal(_em, owner) != RoadDressingRefusal.None || SoundBarriers.GetRefusal(_em, owner, sides) != SoundBarrierRefusal.None) return false;
                    RoadEdging.SetBarrier(_em, owner, sides);
                    return true;
                }
                switch (dressing.kind)
                {
                    case RoadDressingKind.Pillar:
                        if (BuildingRoads.IsLocked(_em, owner)) return false;
                        BridgePillars.Write(_em, owner, dressing);
                        return true;
                    case RoadDressingKind.Wires:
                        if (!SpeedLimitUtils.IsEligible(_em, owner) || BuildingRoads.IsLocked(_em, owner)) return false;
                        RoadDressingUtils.Set(_em, owner, dressing);
                        return true;
                    case RoadDressingKind.Edging:
                        if (RoadDressingUtils.GetChangeRefusal(_em, owner) != RoadDressingRefusal.None) return false;
                        RoadEdging.SetModel(_em, owner, (RoadSides)dressing.side, dressing);
                        return true;
                    default:
                        if (RoadDressingUtils.GetChangeRefusal(_em, owner) != RoadDressingRefusal.None) return false;
                        RoadDressingUtils.Set(_em, owner, dressing);
                        return true;
                }
            }
        }
    }
}
