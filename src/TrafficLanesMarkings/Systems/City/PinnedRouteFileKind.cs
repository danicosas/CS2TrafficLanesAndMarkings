using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Entities;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>The routes pinned in the Adjust Roads window (<see cref="PinnedRouteSystem"/>) in a
    /// <see cref="CityFile"/>: the roads as in <see cref="TrafficRules"/>, then for each route
    ///   route NAME       which may have spaces in it
    ///   road ROAD        one line for each of its roads
    /// A route is in another city when all its roads are.</summary>
    internal sealed class PinnedRouteFileKind : ICityFileKind
    {
        private const string kRoute = "route ";
        private const string kRoad = "road ";

        private sealed class Record
        {
            public string name;
            public readonly List<int> roads = new List<int>();
        }

        public string Key => "pinnedRoutes";
        public int Version => 1;
        public bool TiedToPlace => true;

        public int Collect(CityFileContext context, StringBuilder text)
        {
            var places = new TrafficRules();
            var records = new StringBuilder();
            var routes = new List<(int id, string name)>();
            var roads = new List<Entity>();
            context.pinnedRoutes.GetRoutes(routes);
            int count = 0;
            for (int i = 0; i < routes.Count; i++)
            {
                if (!context.pinnedRoutes.TryGetRoads(routes[i].id, roads)) continue;
                records.Append(kRoute).Append(routes[i].name).Append('\n');
                for (int k = 0; k < roads.Count; k++)
                    records.Append(kRoad).Append(places.EdgeId(context.em, context.prefabs, roads[k]).ToString(CultureInfo.InvariantCulture)).Append('\n');
                count++;
            }
            places.AppendPlaces(text);
            text.Append(records);
            return count;
        }

        public ICityFileEntries Open(CityFileContext context, IReadOnlyList<string> lines)
        {
            var places = new TrafficRules();
            var records = new List<Record>();
            CityFile.ReadLines(lines, line =>
            {
                if (places.TryReadPlace(line)) return;
                if (line.StartsWith(kRoute, StringComparison.Ordinal)) records.Add(new Record { name = line.Substring(kRoute.Length) });
                else if (line.StartsWith(kRoad, StringComparison.Ordinal) && records.Count > 0)
                    records[records.Count - 1].roads.Add(int.Parse(line.Substring(kRoad.Length), NumberStyles.Integer, CultureInfo.InvariantCulture));
                else throw new FormatException();
            });
            return new Entries(context, places, records);
        }

        private sealed class Entries : ICityFileEntries
        {
            private readonly EntityManager _em;
            private readonly PinnedRouteSystem _pinnedRoutes;
            private readonly TrafficRulesImporter _finder;
            private readonly List<Record> _records;
            private readonly Route _route = new Route();

            public int Count => _records.Count;
            public int Matching { get; }

            public Entries(CityFileContext context, TrafficRules places, List<Record> records)
            {
                _em = context.em;
                _pinnedRoutes = context.pinnedRoutes;
                _records = records;
                using var nodes = context.FindNodes();
                _finder = new TrafficRulesImporter(context.em, context.prefabs, context.leftHandTraffic, places, nodes);
                for (int i = 0; i < records.Count; i++)
                    if (TryFind(records[i])) Matching++;
            }

            // Into _route.
            private bool TryFind(Record record)
            {
                // A road that is not there is Entity.Null, which Build refuses.
                return RouteUtils.Build(_em, record.roads.ConvertAll(_finder.EdgeOf), _route);
            }

            public void BeginBatch()
            {
            }

            public bool Apply(int index) => TryFind(_records[index]) && _pinnedRoutes.Pin(_route.edges, _records[index].name);
        }
    }
}
