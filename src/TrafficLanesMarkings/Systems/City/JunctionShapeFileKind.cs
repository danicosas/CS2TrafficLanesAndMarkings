using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game.Net;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>Junction Shape in a <see cref="CityFile"/>, one entry per node type and per road
    /// end: the junctions and roads as in <see cref="TrafficRules"/>, then
    ///   type NODE kind     a <see cref="JunctionTypeKind"/>, since version 2
    ///   end NODE EDGE offset shift rotation level slope stretch twist     as in <see cref="RoadEndValues"/>
    /// They go on through JunctionTypeUtils and JunctionShapeUtils, so the limits of this city's
    /// junction count. A junction that is in the file loses its own type and values. None go on
    /// while another mod shapes the junctions (ModConflicts.Shapes): without the Junction Shape tool
    /// the player could not take them off again.</summary>
    internal sealed class JunctionShapeFileKind : ICityFileKind
    {
        private const string kRecord = "end";
        private const string kTypeRecord = "type";

        public string Key => "shapes";
        public int Version => 2;
        public bool TiedToPlace => true;

        public int Collect(CityFileContext context, StringBuilder text)
        {
            EntityManager em = context.em;
            var places = new TrafficRules();
            var records = new StringBuilder();
            int count = 0;

            void Add(Entity edge, Entity node, in RoadEndValues values)
            {
                if (values.IsDefault) return;
                int nodeId = places.NodeId(em, node), edgeId = places.EdgeId(em, context.prefabs, edge);
                if (nodeId < 0 || edgeId < 0) return;
                records.Append(kRecord).Append(' ').Append(nodeId).Append(' ').Append(edgeId)
                    .Append(' ').Append(F(values.offset)).Append(' ').Append(F(values.shift)).Append(' ').Append(F(values.rotation))
                    .Append(' ').Append((int)values.level).Append(' ').Append(F(values.slope))
                    .Append(' ').Append(F(values.stretch)).Append(' ').Append(F(values.twist)).Append('\n');
                count++;
            }

            using var nodes = context.Find(new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<JunctionType>() });
            for (int i = 0; i < nodes.Length; i++)
            {
                int nodeId = places.NodeId(em, nodes[i]);
                if (nodeId < 0) continue;
                records.Append(kTypeRecord).Append(' ').Append(nodeId).Append(' ').Append((int)em.GetComponentData<JunctionType>(nodes[i]).kind).Append('\n');
                count++;
            }
            using var edges = context.Find(new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<RoadEndShape>() });
            for (int i = 0; i < edges.Length; i++)
            {
                Edge ends = em.GetComponentData<Edge>(edges[i]);
                RoadEndShape shape = JunctionShapeUtils.Read(em, edges[i]);
                Add(edges[i], ends.m_Start, shape.start);
                Add(edges[i], ends.m_End, shape.end);
            }
            places.AppendPlaces(text);
            text.Append(records);
            return count;
        }

        private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        public ICityFileEntries Open(CityFileContext context, IReadOnlyList<string> lines)
        {
            var places = new TrafficRules();
            var ends = new List<End>();
            var types = new List<(int node, JunctionTypeKind kind)>();
            CityFile.ReadLines(lines, line =>
            {
                if (places.TryReadPlace(line)) return;
                string[] t = line.Split(' ');
                if (t[0] == kTypeRecord)
                {
                    types.Add((I(t[1]), (JunctionTypeKind)I(t[2])));
                    return;
                }
                if (t[0] != kRecord) throw new FormatException();
                ends.Add(new End
                {
                    node = I(t[1]),
                    edge = I(t[2]),
                    values = new RoadEndValues
                    {
                        offset = P(t[3]), shift = P(t[4]), rotation = P(t[5]), level = (RoadEndLevel)I(t[6]), slope = P(t[7]),
                        stretch = P(t[8]), twist = P(t[9]),
                    },
                });
            });
            return new Entries(context, places, types, ends);
        }

        private static int I(string token) => int.Parse(token, NumberStyles.Integer, CultureInfo.InvariantCulture);

        private static float P(string token)
        {
            float value = float.Parse(token, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new FormatException();
            return value;
        }

        private struct End
        {
            public int node;
            public int edge;
            public RoadEndValues values;
        }

        private sealed class Entries : ICityFileEntries
        {
            private readonly EntityManager _em;
            private readonly TrafficRulesImporter _finder;
            private readonly bool _leftHandTraffic;
            // First the types, which decide about some of the values.
            private readonly List<(int node, JunctionTypeKind kind)> _types;
            private readonly List<End> _ends;
            // The file's junctions that have lost what they had.
            private readonly HashSet<int> _started = new HashSet<int>();
            private readonly List<JunctionRoadEnd> _roads = new List<JunctionRoadEnd>();

            public int Count => _types.Count + _ends.Count;
            public int Matching { get; }

            public Entries(CityFileContext context, TrafficRules places, List<(int node, JunctionTypeKind kind)> types, List<End> ends)
            {
                _em = context.em;
                _leftHandTraffic = context.leftHandTraffic;
                _types = types;
                _ends = ends;
                using var nodes = context.FindNodes();
                _finder = new TrafficRulesImporter(context.em, context.prefabs, context.leftHandTraffic, places, nodes);
                for (int i = 0; i < types.Count; i++)
                    if (_finder.NodeOf(types[i].node) != Entity.Null) Matching++;
                for (int i = 0; i < ends.Count; i++)
                    if (_finder.NodeOf(ends[i].node) != Entity.Null && _finder.EdgeOf(ends[i].edge) != Entity.Null) Matching++;
            }

            public void BeginBatch()
            {
            }

            public bool Apply(int index)
            {
                if (ModConflicts.IsToolBlocked(JunctionShapeToolSystem.kToolKey)) return false;
                if (index < _types.Count)
                {
                    var type = _types[index];
                    Entity junction = _finder.NodeOf(type.node);
                    if (junction == Entity.Null || JunctionShapeUtils.GetChangeRefusal(_em, junction) != JunctionShapeRefusal.None) return false;
                    if (_started.Add(type.node)) ResetOthers(type.node, junction);
                    if (type.kind == JunctionTypeKind.UTurn && (!JunctionTypeUtils.CanTurnRound || JunctionTypeUtils.IsMedianClosed(_em, junction))) return false;
                    JunctionTypeUtils.Set(_em, junction, type.kind, _leftHandTraffic);
                    return JunctionTypeUtils.Get(_em, junction) == type.kind;
                }
                End end = _ends[index - _types.Count];
                Entity node = _finder.NodeOf(end.node), edge = _finder.EdgeOf(end.edge);
                if (node == Entity.Null || edge == Entity.Null || JunctionShapeUtils.GetChangeRefusal(_em, node) != JunctionShapeRefusal.None) return false;
                if (_started.Add(end.node)) ResetOthers(end.node, node);
                return JunctionShapeUtils.SetValues(_em, node, edge, end.values);
            }

            /// <summary>Takes the junction's type, and the values of the road ends the file has none
            /// for. Those it has some for are written over: what the game keeps by itself cannot be
            /// measured anew before the road is built without them.</summary>
            private void ResetOthers(int fileNode, Entity node)
            {
                JunctionTypeUtils.Reset(_em, node, _leftHandTraffic);
                JunctionShapeUtils.CollectEnds(_em, node, _roads);
                for (int i = 0; i < _roads.Count; i++)
                {
                    JunctionRoadEnd road = _roads[i];
                    if (road.values.IsDefault || _ends.Exists(e => e.node == fileNode && _finder.EdgeOf(e.edge) == road.edge)) continue;
                    JunctionShapeUtils.SetValues(_em, node, road.edge, default);
                }
            }
        }
    }
}
