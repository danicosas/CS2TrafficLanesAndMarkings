using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>The buildings whose roads the player opened to the tools
    /// (<see cref="EditableBuildingRoads"/>) in a <see cref="CityFile"/>: the roads as in
    /// <see cref="TrafficRules"/>, then
    ///   building ROAD ROAD ...     all roads of one building, by which another city knows it
    /// A building is in another city when one of these roads is there and belongs to a
    /// building.</summary>
    internal sealed class BuildingRoadsFileKind : ICityFileKind
    {
        private const string kBuilding = "building";

        public string Key => "buildingRoads";
        public int Version => 1;
        public bool TiedToPlace => true;

        public int Collect(CityFileContext context, StringBuilder text)
        {
            var places = new TrafficRules();
            var records = new StringBuilder();
            var roads = new List<Entity>();
            int count = 0;
            using (var buildings = context.Find(new[] { ComponentType.ReadOnly<EditableBuildingRoads>() }))
            {
                for (int i = 0; i < buildings.Length; i++)
                {
                    roads.Clear();
                    BuildingRoads.Collect(context.em, buildings[i], roads);
                    bool any = false;
                    for (int k = 0; k < roads.Count; k++)
                    {
                        int road = places.EdgeId(context.em, context.prefabs, roads[k]);
                        if (road < 0) continue;
                        if (!any) records.Append(kBuilding);
                        any = true;
                        records.Append(' ').Append(road.ToString(CultureInfo.InvariantCulture));
                    }
                    if (!any) continue;
                    records.Append('\n');
                    count++;
                }
            }
            places.AppendPlaces(text);
            text.Append(records);
            return count;
        }

        public ICityFileEntries Open(CityFileContext context, IReadOnlyList<string> lines)
        {
            var places = new TrafficRules();
            var records = new List<int[]>();
            CityFile.ReadLines(lines, line =>
            {
                if (!places.TryReadPlace(line)) records.Add(ReadRecord(line));
            });
            return new Entries(context, places, records);
        }

        private static int[] ReadRecord(string line)
        {
            string[] t = line.Split(' ');
            if (t[0] != kBuilding || t.Length < 2) throw new FormatException();
            var roads = new int[t.Length - 1];
            for (int i = 0; i < roads.Length; i++) roads[i] = int.Parse(t[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture);
            return roads;
        }

        private sealed class Entries : ICityFileEntries
        {
            private readonly EntityManager _em;
            private readonly EditNetworkToolSystem _tool;
            private readonly TrafficRulesImporter _finder;
            // The file's roads of each building.
            private readonly List<int[]> _records;

            public int Count => _records.Count;
            public int Matching { get; }

            public Entries(CityFileContext context, TrafficRules places, List<int[]> records)
            {
                _em = context.em;
                _tool = context.editNetworkTool;
                _records = records;
                using var nodes = context.FindNodes();
                _finder = new TrafficRulesImporter(context.em, context.prefabs, context.leftHandTraffic, places, nodes);
                for (int i = 0; i < records.Count; i++)
                    if (BuildingOf(records[i]) != Entity.Null) Matching++;
            }

            private Entity BuildingOf(int[] roads)
            {
                for (int i = 0; i < roads.Length; i++)
                {
                    Entity road = _finder.EdgeOf(roads[i]);
                    Entity building = road == Entity.Null ? Entity.Null : BuildingRoads.TopBuilding(_em, road);
                    if (building != Entity.Null) return building;
                }
                return Entity.Null;
            }

            public void BeginBatch()
            {
            }

            public bool Apply(int index)
            {
                Entity building = BuildingOf(_records[index]);
                return building != Entity.Null && _tool.OpenRoadsOf(building);
            }
        }
    }
}
