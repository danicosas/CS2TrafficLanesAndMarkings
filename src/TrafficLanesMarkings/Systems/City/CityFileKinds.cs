using System;
using System.Collections.Generic;
using System.Text;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Tool;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// One kind of settings in a <see cref="CityFile"/>. A new kind is one class with this
    /// interface, one line in <see cref="CityFileKinds"/> and its name in the UI's i18n\strings.ts
    /// ("cityFile.kind.KEY").
    /// </summary>
    internal interface ICityFileKind
    {
        /// <summary>One word; names the section in the file, so it never changes.</summary>
        string Key { get; }

        /// <summary>Of the lines <see cref="Collect"/> writes; up by one when they change in a way
        /// an earlier version of the mod would read wrongly. <see cref="Open"/> reads the older
        /// ones too.</summary>
        int Version { get; }

        /// <summary>The settings sit on junctions or roads, which another city may not have.
        /// </summary>
        bool TiedToPlace { get; }

        /// <summary>Appends the loaded city's settings of this kind, one record per line. Returns
        /// how many there are.</summary>
        int Collect(CityFileContext context, StringBuilder text);

        /// <summary>Reads the lines of a section and looks their places up in the loaded city,
        /// without changing anything. Throws FormatException for lines it cannot read.</summary>
        ICityFileEntries Open(CityFileContext context, IReadOnlyList<string> lines);
    }

    /// <summary>The settings of one section, opened on the loaded city.</summary>
    internal interface ICityFileEntries
    {
        int Count { get; }

        /// <summary>How many of them have their junction or road in this city; all of them for a
        /// kind that is not tied to a place.</summary>
        int Matching { get; }

        /// <summary>Called before the first <see cref="Apply"/> of each frame: what was changed in
        /// the frame before has been built by now.</summary>
        void BeginBatch();

        /// <summary>Puts one setting on the city, the way the tool or window it belongs to does.
        /// False when it was skipped. Called once for each, in order.</summary>
        bool Apply(int index);
    }

    /// <summary>What the kinds need of the loaded city. Made for one export or import; main
    /// thread only.</summary>
    internal sealed class CityFileContext
    {
        public readonly EntityManager em;
        public readonly PrefabSystem prefabs;
        public readonly MarkingNodeToolSystem markingTool;
        public readonly EditNetworkToolSystem editNetworkTool;
        public readonly PinnedRouteSystem pinnedRoutes;
        public readonly bool leftHandTraffic;
        public readonly string city;

        private TrafficRules _rules;

        public CityFileContext(World world)
        {
            em = world.EntityManager;
            prefabs = world.GetOrCreateSystemManaged<PrefabSystem>();
            markingTool = world.GetOrCreateSystemManaged<MarkingNodeToolSystem>();
            editNetworkTool = world.GetOrCreateSystemManaged<EditNetworkToolSystem>();
            pinnedRoutes = world.GetOrCreateSystemManaged<PinnedRouteSystem>();
            var configuration = world.GetOrCreateSystemManaged<CityConfigurationSystem>();
            leftHandTraffic = configuration.leftHandTraffic;
            city = configuration.cityName ?? "";
        }

        /// <summary>What there is in the city with all of one set of components and, if given, any
        /// of another; no previews and nothing that is being removed. For the caller to
        /// dispose.</summary>
        public NativeArray<Entity> Find(ComponentType[] all, params ComponentType[] any)
        {
            using EntityQuery query = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = all,
                Any = any,
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            return query.ToEntityArray(Allocator.Temp);
        }

        /// <summary>Every junction and other node of the city, to look places up in.</summary>
        public NativeArray<Entity> FindNodes() => Find(new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>() });

        /// <summary>The city's traffic rules, gathered once for all kinds of them.</summary>
        public TrafficRules Rules
        {
            get
            {
                if (_rules != null) return _rules;
                // Upgraded is the game's own component for road upgrades; crossings and traffic
                // lights changed with the tools live there.
                using var nodes = Find(new[] { ComponentType.ReadOnly<Node>() },
                    ComponentType.ReadOnly<LaneConnector>(), ComponentType.ReadOnly<LaneArrow>(), ComponentType.ReadOnly<PrioritySign>(),
                    ComponentType.ReadOnly<JunctionRule>(), ComponentType.ReadOnly<Upgraded>(), ComponentType.ReadOnly<TrafficLightChoice>(),
                    ComponentType.ReadOnly<TrafficLightProgram>(), ComponentType.ReadOnly<TrainSignalHold>());
                using var edges = Find(new[] { ComponentType.ReadOnly<Edge>() },
                    ComponentType.ReadOnly<SpeedLimit>(), ComponentType.ReadOnly<ParkingBan>(), ComponentType.ReadOnly<VehicleRestriction>(),
                    ComponentType.ReadOnly<Upgraded>());
                return _rules = TrafficRules.Collect(em, prefabs, leftHandTraffic, city, nodes, edges, wholeCity: true);
            }
        }
    }

    /// <summary>The kinds of settings a <see cref="CityFile"/> holds.</summary>
    internal static class CityFileKinds
    {
        public static readonly ICityFileKind RoadLines = new RoadTypeLineFileKind();
        public static readonly ICityFileKind Markings = new MarkingFileKind();

        /// <summary>In the order they are written, listed and imported: what the whole city has
        /// first, because some of it decides what the tools may do at a junction; the buildings
        /// whose roads are open to the tools before anything on those roads; lights before
        /// signs, which go when lights come, and before the programs that need them; lanes before
        /// what is drawn on them.</summary>
        public static readonly ICityFileKind[] All =
        {
            new CitySettingsFileKind(),
            RoadLines,
            new RoadTypeSpeedFileKind(),
            new BuildingRoadsFileKind(),
            new JunctionShapeFileKind(),
            new TrafficRuleFileKind("lights", RuleKind.Lights),
            new TrafficRuleFileKind("connectors", RuleKind.Connector),
            new TrafficRuleFileKind("arrows", RuleKind.Arrow),
            new TrafficRuleFileKind("signs", RuleKind.Sign),
            new TrafficRuleFileKind("restrictions", RuleKind.Junction, RuleKind.Crossing),
            new LightProgramFileKind(),
            new TrafficRuleFileKind("trainSignals", RuleKind.TrainSignal),
            new TrafficRuleFileKind("speeds", RuleKind.Speed),
            new TrafficRuleFileKind("parking", RuleKind.Parking),
            new TrafficRuleFileKind("vehicles", RuleKind.Vehicles),
            new RoadDressingFileKind(),
            new RoadSignFileKind(),
            new PinnedRouteFileKind(),
            Markings,
        };

        /// <summary>The kinds a new city can start from.</summary>
        public static IEnumerable<ICityFileKind> WholeCity => Array.FindAll(All, kind => !kind.TiedToPlace);

        /// <summary>Null for a kind this version does not know.</summary>
        public static ICityFileKind Find(string key) => Array.Find(All, kind => kind.Key == key);
    }
}
