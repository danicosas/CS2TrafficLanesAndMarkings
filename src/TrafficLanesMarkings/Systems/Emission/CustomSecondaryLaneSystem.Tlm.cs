using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Prefabs;
using Edge = Game.Net.Edge;

namespace TrafficLanesMarkings.Systems.Emission;

// The TLM checks of the secondary lane pass, kept out of the vanilla copy so its diff stays a few
// marked lines (see the header of CustomSecondaryLaneSystem.cs).
public partial class CustomSecondaryLaneSystem
{
	/// <summary>The parallel parking clones, and whether banned sides lose them (the automatic
	/// layer is on and Parking Restrictions is switched on for the city), handed to the job each
	/// frame. Prefab entities are looked up on every update because the clone
	/// systems' UpdatePrefab recreates them.</summary>
	public struct TlmParkingPrefabs
	{
		public Entity lineEU;
		public Entity lineNA;
		public Entity endEU;
		public Entity endNA;
		public bool enabled;

		public static TlmParkingPrefabs Get(ParkingLineCloneSystem clones)
		{
			var result = new TlmParkingPrefabs { enabled = AutoMarkingSystem.ParkingLinesFollowBans };
			if (clones != null) clones.GetCloneEntities(out result.lineEU, out result.lineNA, out result.endEU, out result.endNA);
			return result;
		}

		public bool Contains(Entity prefab)
			=> prefab != Entity.Null && (prefab == lineEU || prefab == lineNA || prefab == endEU || prefab == endNA);
	}

	/// <summary>The line style clones for the city's theme, indexed by MarkingStyle value, handed
	/// to the job each frame for restyled lines along roads. Entities are looked up every update
	/// for the same reason as <see cref="TlmParkingPrefabs"/>.</summary>
	public struct TlmLineStyles
	{
		public FixedList512Bytes<Entity> prefabs;

		public Entity Get(int style) => style >= 0 && style < prefabs.Length ? prefabs[style] : Entity.Null;
	}

	private static readonly int s_TlmStyleCount = System.Enum.GetValues(typeof(MarkingStyle)).Length;
	private EdgeLineCloneSystem m_TlmEdgeLineCloneSystem;
	private PrefabSystem m_TlmPrefabSystem;
	private RoadTypeLineSystem m_TlmRoadTypeLineSystem;

	private TlmLineStyles TlmGetLineStyles()
	{
		var result = new TlmLineStyles();
		m_TlmEdgeLineCloneSystem ??= World.GetOrCreateSystemManaged<EdgeLineCloneSystem>();
		m_TlmPrefabSystem ??= World.GetOrCreateSystemManaged<PrefabSystem>();
		bool isNA = MarkingSublanes.IsNATheme(m_TlmPrefabSystem, m_CityConfigurationSystem);
		for (int i = 0; i < s_TlmStyleCount && result.prefabs.Length < result.prefabs.Capacity; i++)
			result.prefabs.Add(m_TlmEdgeLineCloneSystem.GetCloneEntity((MarkingStyle)i, isNA));
		return result;
	}

	/// <summary>The defaults per road type. OnUpdate gives the job's handle back with
	/// AddTableReader, which keeps the table alive while the job reads it.</summary>
	private RoadTypeLineTable TlmGetTypeLines()
	{
		m_TlmRoadTypeLineSystem ??= World.GetOrCreateSystemManaged<RoadTypeLineSystem>();
		return m_TlmRoadTypeLineSystem.GetTable();
	}

	private partial struct UpdateLanesJob
	{
		/// <summary>The player's setting (MarkingEdgeLine) for the road line a marking of
		/// <paramref name="owner"/> is about to be painted along, the boundary of the two lane
		/// corners. True: leave the marking out (hidden, or the restyled line was already painted
		/// at this corner). A restyled line gets <paramref name="prefab"/> swapped for its style's
		/// clone. A line without a setting on the edge follows the default for the road type
		/// (RoadTypeLineSystem). An edge without settings costs one more test while no road type
		/// has a default.
		/// <paramref name="otherLane"/> is Entity.Null where a lane has no lane beside it (an outer
		/// edge, a strip of pavement without a lane): the game paints its edge line there, and that
		/// line takes settings and defaults like any other. Keep it so: road packs rely on it.</summary>
		private bool TlmEdgeLine(Entity owner, Entity lane, bool inverted, Entity otherLane, bool otherInverted, ref Entity prefab, ref bool restyledHere)
		{
			bool own = m_TlmEdgeLines.TryGetBuffer(owner, out var lines) && lines.Length != 0;
			int2 slice = default;
			bool byType = m_TlmTypeLines.any && m_PrefabRefData.TryGetComponent(owner, out var ownerPrefab) && m_TlmTypeLines.slices.TryGetValue(ownerPrefab.m_Prefab, out slice);
			if (!own && !byType) return false;
			bool haveA = TlmBoundary(owner, lane, inverted, out float a);
			bool haveB = TlmBoundary(owner, otherLane, otherInverted, out float b);
			for (int i = 0; own && i < lines.Length; i++)
			{
				var line = lines[i];
				if (TlmMatches(line.lateralM, haveA, a, haveB, b)) return TlmDraw(line.mode, line.style, ref prefab, ref restyledHere);
			}
			for (int i = slice.x; i < slice.y; i++)
			{
				var line = m_TlmTypeLines.lines[i];
				if (TlmMatches(line.lateralM, haveA, a, haveB, b)) return TlmDraw(line.mode, line.style, ref prefab, ref restyledHere);
			}
			return false;
		}

		private static bool TlmMatches(float lateralM, bool haveA, float a, bool haveB, float b)
			=> (haveA && math.abs(lateralM - a) < MarkingEdgeLine.kMatchM) || (haveB && math.abs(lateralM - b) < MarkingEdgeLine.kMatchM);

		/// <summary>Carries out a setting or a default for a line; returns as
		/// <see cref="TlmEdgeLine"/> does. Game, and a mode this version does not know, leave the
		/// marking as the game paints it.</summary>
		private bool TlmDraw(MarkingEdgeLineMode mode, int style, ref Entity prefab, ref bool restyledHere)
		{
			switch (mode)
			{
				case MarkingEdgeLineMode.Hidden:
					return true;
				case MarkingEdgeLineMode.Restyled:
					if (restyledHere) return true;
					Entity clone = m_TlmLineStyles.Get(style);
					if (!TlmUsable(clone)) clone = m_TlmLineStyles.Get((int)MarkingStyle.Solid);
					if (!TlmUsable(clone)) return false;
					prefab = clone;
					restyledHere = true;
					return false;
				default:
					return false;
			}
		}

		private bool TlmUsable(Entity prefab)
			=> prefab != Entity.Null && m_PrefabSecondaryLaneData.HasComponent(prefab) && m_PrefabLaneArchetypeData.HasComponent(prefab);

		/// <summary>Lateral position in the edge's composition of one side of an edge lane:
		/// metres from the centre, positive to the edge's right. A corner that is not inverted
		/// is the lane's right side in its own direction (UpdateLanes adds it with
		/// MathUtils.Right); a lane flagged Invert in the composition runs against the edge
		/// (LaneSystem.CreateEdgeLane inverts it), so its right side is the edge's left.</summary>
		private bool TlmBoundary(Entity edge, Entity lane, bool inverted, out float lateralM)
		{
			lateralM = 0f;
			if (lane == Entity.Null || !m_LaneData.TryGetComponent(lane, out var laneData)) return false;
			if (!m_TlmCompositionData.TryGetComponent(edge, out var composition) || !m_TlmCompositionLanes.TryGetBuffer(composition.m_Edge, out var compositionLanes)) return false;
			int index = laneData.m_MiddleNode.GetLaneIndex() & 0xFF;
			for (int i = 0; i < compositionLanes.Length; i++)
			{
				var entry = compositionLanes[i];
				if (entry.m_Index != index || (entry.m_Flags & (LaneFlags.Master | LaneFlags.Secondary)) != 0) continue;
				if (!m_PrefabLaneData.TryGetComponent(entry.m_Lane, out var laneDataPrefab)) return false;
				float half = laneDataPrefab.m_Width * 0.5f;
				bool edgeRight = inverted == ((entry.m_Flags & LaneFlags.Invert) != 0);
				lateralM = entry.m_Position.x + (edgeRight ? half : -half);
				return true;
			}
			return false;
		}

		/// <summary>True when <paramref name="marking"/> is one of the parallel parking clones and
		/// <paramref name="lane"/> is a parking lane of the owner on a side where the player banned
		/// parking (ParkingBan, the same side test as ParkingBanSystem.SideOf).</summary>
		private bool TlmSkipParking(Entity owner, Entity lane, Entity marking)
		{
			if (!m_TlmParkingPrefabs.enabled || lane == Entity.Null || !m_TlmParkingPrefabs.Contains(marking)) return false;
			if (!m_ParkingBans.TryGetComponent(owner, out var ban) || ban.sides == RoadSides.None) return false;
			if (!m_ParkingLaneData.TryGetComponent(lane, out var parking)) return false;
			RoadSides side = (parking.m_Flags & ParkingLaneFlags.RightSide) != 0 ? RoadSides.Right : RoadSides.Left;
			return (ban.sides & side) != 0;
		}

		/// <summary>True when <paramref name="lane"/> is a crosswalk of the node and the road it
		/// crosses is set to hide its crosswalk paint. Which road that is, and the setting, come
		/// from <see cref="CrosswalkPaint"/>, which CrosswalkPaintSystem uses too.</summary>
		private bool TlmHideCrosswalk(Entity node, Entity lane)
		{
			if (!m_MarkingApproaches.TryGetBuffer(node, out var approaches) || approaches.Length == 0) return false;
			if (!m_PedestrianLaneData.TryGetComponent(lane, out var pedestrian) || (pedestrian.m_Flags & PedestrianLaneFlags.Crosswalk) == 0) return false;
			if (!m_ConnectedEdges.TryGetBuffer(node, out var connected)) return false;
			float2 middle = MathUtils.Position(m_CurveData[lane].m_Bezier, 0.5f).xz;
			Entity crossed = CrosswalkPaint.CrossedRoad(node, middle, connected, ref m_EdgeData, ref m_EdgeGeometryData);
			return CrosswalkPaint.IsHidden(approaches, crossed);
		}
	}
}
