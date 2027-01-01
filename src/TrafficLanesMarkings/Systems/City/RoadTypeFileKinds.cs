using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Collections;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>The city's defaults per road type for the game's lines in a
    /// <see cref="CityFile"/>, one entry per road type: the records of
    /// <see cref="RoadTypeRecords"/>. A line of the file takes the place of the default the city
    /// has for it; a type that is not installed is added and waits. What packs give is not the
    /// city's and stays out.</summary>
    internal sealed class RoadTypeLineFileKind : ICityFileKind
    {
        public string Key => "roadLines";
        // 2: roadpositions and roadsection. Version 1 has neither, so its lines are read as
        // where they were seen.
        public int Version => 2;
        public bool TiedToPlace => false;

        public int Collect(CityFileContext context, StringBuilder text)
        {
            var lines = new List<RoadTypeLine>();
            RoadTypeLineSystem.GetCityEntries(lines);
            return RoadTypeRecords.Append(text, lines);
        }

        public ICityFileEntries Open(CityFileContext context, IReadOnlyList<string> lines)
        {
            var records = new RoadTypeRecords(asSeen: true);
            CityFile.ReadLines(lines, line =>
            {
                if (!records.TryRead(line)) throw new FormatException();
            });
            return new Entries(records.lines);
        }

        private sealed class Entries : ICityFileEntries
        {
            private readonly List<List<RoadTypeLine>> _types = new List<List<RoadTypeLine>>();

            public int Count => _types.Count;
            public int Matching => _types.Count;

            public Entries(List<RoadTypeLine> lines)
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    RoadTypeLine line = lines[i];
                    List<RoadTypeLine> type = _types.Find(known => RoadTypeRecords.SameType(known[0], line));
                    if (type == null) _types.Add(type = new List<RoadTypeLine>());
                    type.Add(line);
                }
            }

            public void BeginBatch()
            {
            }

            public bool Apply(int index)
            {
                RoadTypeLineSystem.AddCityEntries(_types[index]);
                return true;
            }
        }
    }

    /// <summary>The city's default speeds per road type in a <see cref="CityFile"/>:
    ///   roadspeed TYPE METRESPERSECOND NAME     the road type as in <see cref="RoadTypeRecords"/>,
    ///                                           its name last because it may have spaces in it
    /// One in the file takes the place of the one the city has.</summary>
    internal sealed class RoadTypeSpeedFileKind : ICityFileKind
    {
        private const string kRecord = "roadspeed";

        public string Key => "roadSpeeds";
        public int Version => 1;
        public bool TiedToPlace => false;

        public int Collect(CityFileContext context, StringBuilder text)
        {
            var speeds = new List<RoadTypeSpeed>();
            RoadTypeSpeedSystem.GetCityEntries(speeds);
            int count = 0;
            for (int i = 0; i < speeds.Count; i++)
            {
                string name = speeds[i].prefabName.ToString().Replace('\n', ' ').Replace('\r', ' ').Trim();
                // Without a name the record could not be read back.
                if (speeds[i].prefabType.IsEmpty || name.Length == 0) continue;
                text.Append(kRecord).Append(' ').Append(speeds[i].prefabType.ToString())
                    .Append(' ').Append(speeds[i].speed.ToString("R", CultureInfo.InvariantCulture)).Append(' ').Append(name).Append('\n');
                count++;
            }
            return count;
        }

        public ICityFileEntries Open(CityFileContext context, IReadOnlyList<string> lines)
        {
            var entries = new Entries();
            CityFile.ReadLines(lines, entries.ReadLine);
            return entries;
        }

        private sealed class Entries : ICityFileEntries
        {
            private readonly List<RoadTypeSpeed> _speeds = new List<RoadTypeSpeed>();

            public int Count => _speeds.Count;
            public int Matching => _speeds.Count;

            public void ReadLine(string line)
            {
                string[] t = line.Split(new[] { ' ' }, 4);
                if (t[0] != kRecord) throw new FormatException();
                float speed = float.Parse(t[2], NumberStyles.Float, CultureInfo.InvariantCulture);
                // Also false for what is not a number.
                if (!(speed > 0f)) throw new FormatException();
                var entry = new RoadTypeSpeed { speed = Math.Min(speed, SpeedLimit.kUnlimited) };
                entry.prefabType.CopyFromTruncated(t[1]);
                entry.prefabName.CopyFromTruncated(t[3]);
                _speeds.Add(entry);
            }

            public void BeginBatch()
            {
            }

            public bool Apply(int index) => RoadTypeSpeedSystem.SetByName(_speeds[index]);
        }
    }
}
