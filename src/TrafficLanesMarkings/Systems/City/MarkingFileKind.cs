using System.Collections.Generic;
using System.Text;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>An entry list whose import can close lanes: what it did, for the window.</summary>
    internal interface IClosesWays
    {
        /// <summary>Ways through junctions that are closed now.</summary>
        int ClosedWays { get; }
        /// <summary>Lanes that would have no way on and keep it.</summary>
        int OpenWays { get; }
    }

    /// <summary>What the marking editor stores on junctions and roads in a
    /// <see cref="CityFile"/>, one entry per junction or road: the records of
    /// <see cref="CityMarkings"/> without its defaults per road type, put on the city by
    /// <see cref="CityMarkingsImporter"/> in place of what is drawn there now, as a paste by hand
    /// does.</summary>
    internal sealed class MarkingFileKind : ICityFileKind
    {
        public string Key => "markings";
        // The records below each junction and road are those of a preset file.
        public int Version => MarkingPresetFile.kFileVersion;
        public bool TiedToPlace => true;

        public int Collect(CityFileContext context, StringBuilder text)
        {
            using var owners = context.Find(System.Array.Empty<ComponentType>(),
                ComponentType.ReadOnly<MarkingLine>(), ComponentType.ReadOnly<MarkingArea>(), ComponentType.ReadOnly<MarkingPointOffset>(),
                ComponentType.ReadOnly<MarkingOverride>(), ComponentType.ReadOnly<MarkingApproach>(), ComponentType.ReadOnly<MarkingEdgeLine>(),
                ComponentType.ReadOnly<MarkingNodeSettings>(), ComponentType.ReadOnly<MarkingSymbol>());
            CityMarkings data = CityMarkings.Collect(context.em, context.prefabs, context.city, owners);
            if (data.unnamed > 0) Mod.log.Warn($"city file: {data.unnamed} roads with markings could not be named and were left out");
            data.AppendPlaces(text);
            return data.places.Count;
        }

        public ICityFileEntries Open(CityFileContext context, IReadOnlyList<string> lines)
        {
            var data = new CityMarkings();
            CityFile.ReadLines(lines, data.ReadLine);
            return new Entries(context, data);
        }

        private sealed class Entries : ICityFileEntries, IClosesWays
        {
            private readonly CityFileContext _context;
            private readonly CityMarkingsImporter _importer;

            public int Count { get; }
            public int Matching => _importer.MatchedNodes + _importer.MatchedEdges;
            public int ClosedWays => _importer.ClosedWays;
            public int OpenWays => _importer.OpenWays;

            public Entries(CityFileContext context, CityMarkings data)
            {
                _context = context;
                using var nodes = context.FindNodes();
                _importer = new CityMarkingsImporter(context.em, context.prefabs, context.leftHandTraffic, data, nodes, replace: true);
                Count = data.places.Count;
            }

            public void BeginBatch()
            {
            }

            public bool Apply(int index)
            {
                if (!_importer.Apply(index, out Entity owner)) return false;
                // The marking tool may have this junction or road selected.
                _context.markingTool.RefreshSelection(owner);
                return true;
            }
        }
    }
}
