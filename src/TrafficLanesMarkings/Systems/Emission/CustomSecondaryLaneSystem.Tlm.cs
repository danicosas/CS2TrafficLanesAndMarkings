using Colossal.Mathematics;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Systems.Prefabs;
using TrafficLanesMarkings.Utilities;
using Temp = Game.Tools.Temp;
using Edge = Game.Net.Edge;
using SubLane = Game.Net.SubLane;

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

	/// <summary>The automatic lines as the options say now (<see cref="AutoLineOptions"/>), handed
	/// to the job each frame. Their markings are always in the lists of the lanes
	/// (SecondaryNetLane), because those cannot change in a running city (EdgeLineCloneSystem); for
	/// each lane the pass asks here whether a marking counts and which clone it is painted with.
	/// AutoLineListSystem asks the same for the lists while another mod's pass paints them.
	/// Entities are looked up every update for the same reason as
	/// <see cref="TlmParkingPrefabs"/>.</summary>
	public struct TlmAutoLines
	{
		private struct Line
		{
			/// <summary>The marking in the lists.</summary>
			public Entity marking;
			/// <summary>The clone of the chosen style; Entity.Null to paint the marking itself.</summary>
			public Entity paint;
			public bool on;
		}

		private FixedList512Bytes<Line> lines;
		private bool anyOff;
		// While the yellow left line is on: the white edge lines of North American cities, which
		// then stay on the curb side.
		private bool curbSideOnly;
		private Entity edgeEU;
		private Entity edgeNA;
		private Entity yellowLeft;
		private Entity highwayEdgeNA;
		/// <summary>The lines beside a center turn lane. They have no option.</summary>
		public Entity turnLaneEU;
		public Entity turnLaneNA;

		public static TlmAutoLines Get(EdgeLineCloneSystem edges, ParkingLineCloneSystem parking)
		{
			AutoLineOptions options = AutoLineOptions.Current;
			var result = new TlmAutoLines { curbSideOnly = options.yellowLeft };
			edges.GetHostedLines(out result.edgeEU, out result.edgeNA, out result.yellowLeft, out result.highwayEdgeNA);
			result.Add(result.edgeEU, edges.GetEdgeLine(options.edgeStyle, false), options.edge);
			result.Add(result.edgeNA, edges.GetEdgeLine(options.edgeStyle, true), options.edge);
			result.Add(result.yellowLeft, Entity.Null, options.yellowLeft);
			parking.GetCloneEntities(out Entity lineEU, out Entity lineNA, out Entity endEU, out Entity endNA);
			result.Add(lineEU, parking.GetLine(options.parkingStyle, false), options.parking);
			result.Add(lineNA, parking.GetLine(options.parkingStyle, true), options.parking);
			result.Add(endEU, parking.GetEnd(options.parkingEndStyle, false), options.parkingEnds);
			result.Add(endNA, parking.GetEnd(options.parkingEndStyle, true), options.parkingEnds);
			return result;
		}

		private void Add(Entity marking, Entity paint, bool on)
		{
			if (marking == Entity.Null) return;
			lines.Add(new Line { marking = marking, paint = paint, on = on });
			anyOff |= !on;
		}

		/// <summary>Whether <paramref name="marking"/> is one that its option has switched off.</summary>
		public bool IsOff(Entity marking)
		{
			if (!anyOff) return false;
			for (int i = 0; i < lines.Length; i++)
				if (lines[i].marking == marking) return !lines[i].on;
			return false;
		}

		/// <summary>Whether every marking in the list of a lane is switched off: such a lane counts
		/// as one without markings, which is no neighbour of the lane beside it.</summary>
		public bool AllOff(DynamicBuffer<SecondaryNetLane> markings)
		{
			if (!anyOff) return false;
			for (int i = 0; i < markings.Length; i++)
				if (!IsOff(markings[i].m_Lane)) return false;
			return true;
		}

		/// <summary>Takes the mirroring to the other side from a white edge line while the yellow
		/// line is there.</summary>
		public void KeepToSide(ref SecondaryNetLane marking)
		{
			if (curbSideOnly && (marking.m_Lane == edgeNA || marking.m_Lane == highwayEdgeNA)) marking.m_Flags &= ~SecondaryNetLaneFlags.CanFlipSides;
		}

		/// <summary>Whether <paramref name="marking"/>, on the curb side of a lane or on the other
		/// one, goes through a junction only where the road does (TlmEndsAtJunction). On the curb
		/// side the edge line follows the curb round the corner.</summary>
		public bool FollowsRoad(Entity marking, bool curbSide)
			=> marking != Entity.Null
				&& (marking == yellowLeft || marking == turnLaneEU || marking == turnLaneNA || (!curbSide && (marking == edgeEU || marking == edgeNA)));

		/// <summary>The clone to paint <paramref name="marking"/> with, or Entity.Null.</summary>
		public Entity PaintOf(Entity marking)
		{
			for (int i = 0; i < lines.Length; i++)
				if (lines[i].marking == marking) return lines[i].paint;
			return Entity.Null;
		}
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
	private JunctionHeightSystem m_TlmJunctionHeightSystem;
	private TurnLaneRoadSystem m_TlmTurnLaneRoadSystem;

	private TlmAutoLines TlmGetAutoLines()
	{
		m_TlmEdgeLineCloneSystem ??= World.GetOrCreateSystemManaged<EdgeLineCloneSystem>();
		m_TlmTurnLaneRoadSystem ??= World.GetOrCreateSystemManaged<TurnLaneRoadSystem>();
		TlmAutoLines result = TlmAutoLines.Get(m_TlmEdgeLineCloneSystem, m_TlmParkingLineCloneSystem);
		m_TlmTurnLaneRoadSystem.GetLines(out result.turnLaneEU, out result.turnLaneNA);
		return result;
	}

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

	/// <summary>Whether any road can have another width than its type, or lean to a side.</summary>
	private bool TlmHasReshapedRoads()
	{
		m_TlmJunctionHeightSystem ??= World.GetOrCreateSystemManaged<JunctionHeightSystem>();
		return m_TlmJunctionHeightSystem.HasValues;
	}

	private partial struct UpdateLanesJob
	{
		/// <summary>What a marking from the list of a lane is painted with: the clone of the chosen
		/// style for an automatic line, else the marking itself.</summary>
		private Entity TlmAutoPaint(Entity marking)
		{
			Entity clone = m_TlmAutoLines.PaintOf(marking);
			return TlmUsable(clone) ? clone : marking;
		}

		private const CarLaneFlags kTlmUTurns = CarLaneFlags.UTurnLeft | CarLaneFlags.UTurnRight;
		private const CarLaneFlags kTlmSharpTurns = CarLaneFlags.TurnLeft | CarLaneFlags.TurnRight;

		/// <summary>Whether to leave out an automatic line at a junction: one that would go on from
		/// its road into the junction. The game has no such test: it paints an edge line beside every
		/// lane of a junction that has no lane beside it, and only cuts it where other lanes pass.
		/// The two lanes are those of the line's corners; <paramref name="otherLane"/> can be
		/// Entity.Null.</summary>
		private bool TlmEndsAtJunction(DynamicBuffer<SubLane> lanes, Entity marking, Entity lane, bool inverted, Entity otherLane, bool otherInverted)
		{
			if (!m_TlmAutoLines.FollowsRoad(marking, curbSide: inverted == m_LeftHandTraffic)) return false;
			return TlmLeavesRoad(lanes, lane, inverted) || (otherLane != Entity.Null && TlmLeavesRoad(lanes, otherLane, otherInverted));
		}

		/// <summary>Whether a lane of a junction does more than lead its road on, seen from one of
		/// its sides (left when <paramref name="inverted"/>, as in LaneCorner). It leads the road on
		/// where no more than two roads meet, where highways merge or split, and where it makes no
		/// sharp turn and no lane from or to a third road passes, joins or leaves on that side: the
		/// inner side of a ring, the closed side of a one-way street with a side street.
		/// The ways into and out of a ring never do; they are told from the ring by their ends, as for
		/// RequireRoundabout in the pass, because the game gives a turn flag only to the ways out.
		/// What turns and what is a highway are the game's flags on the lane (LaneSystem.CreateNodeLane),
		/// what passes is the list by which it cuts the line (GetCutRanges).</summary>
		private bool TlmLeavesRoad(DynamicBuffer<SubLane> lanes, Entity lane, bool inverted)
		{
			if (!m_CarLaneData.TryGetComponent(lane, out var carLane) || !m_LaneData.TryGetComponent(lane, out var way)) return false;
			bool isRing = (carLane.m_Flags & CarLaneFlags.Roundabout) != 0;
			if ((carLane.m_Flags & kTlmUTurns) != 0) return true;
			if (isRing && (!way.m_StartNode.OwnerEquals(way.m_MiddleNode) || !way.m_EndNode.OwnerEquals(way.m_MiddleNode))) return true;
			if (!TlmHasThirdRoad(lanes, way)) return false;
			if ((carLane.m_Flags & kTlmSharpTurns) != 0) return true;
			if (!isRing && TlmHasHighway(lanes) && !TlmRoadsCross(lanes)) return false;
			if (!m_LaneOverlaps.TryGetBuffer(lane, out var overlaps)) return false;
			OverlapFlags side = inverted ? OverlapFlags.OverlapLeft : OverlapFlags.OverlapRight;
			for (int i = 0; i < overlaps.Length; i++)
			{
				if ((overlaps[i].m_Flags & side) != 0 && TlmPasses(overlaps[i], out var other) && TlmIsThirdRoad(way, other)) return true;
			}
			return false;
		}

		/// <summary>Whether ordinary car lanes of the junction lead from or to another road than the
		/// two of <paramref name="way"/>.</summary>
		private bool TlmHasThirdRoad(DynamicBuffer<SubLane> lanes, Lane way)
		{
			for (int i = 0; i < lanes.Length; i++)
			{
				Entity lane = lanes[i].m_SubLane;
				if (TlmIsOrdinary(lane) && m_LaneData.TryGetComponent(lane, out var other) && TlmIsThirdRoad(way, other)) return true;
			}
			return false;
		}

		/// <summary>Whether a highway goes on through the junction. The game's flag is only on lanes
		/// with a highway at both ends, so the lane of a ramp that is another kind of road goes by the
		/// highway it joins or leaves.</summary>
		private bool TlmHasHighway(DynamicBuffer<SubLane> lanes)
		{
			for (int i = 0; i < lanes.Length; i++)
			{
				Entity lane = lanes[i].m_SubLane;
				if (TlmIsOrdinary(lane) && (m_CarLaneData[lane].m_Flags & CarLaneFlags.Highway) != 0) return true;
			}
			return false;
		}

		/// <summary>Whether a lane of the junction passes over one between other roads. Lanes from
		/// the same road or to the same one only split or merge.</summary>
		private bool TlmRoadsCross(DynamicBuffer<SubLane> lanes)
		{
			for (int i = 0; i < lanes.Length; i++)
			{
				Entity lane = lanes[i].m_SubLane;
				if (!TlmIsOrdinary(lane) || !m_LaneData.TryGetComponent(lane, out var way) || !m_LaneOverlaps.TryGetBuffer(lane, out var overlaps)) continue;
				for (int j = 0; j < overlaps.Length; j++)
				{
					if (TlmPasses(overlaps[j], out var other) && TlmIsThirdRoad(way, other)
						&& !way.m_StartNode.OwnerEquals(other.m_StartNode) && !way.m_EndNode.OwnerEquals(other.m_EndNode)) return true;
				}
			}
			return false;
		}

		/// <summary>Not one for vehicles that have no other way (Unsafe), nor one kept for emergency
		/// vehicles.</summary>
		private bool TlmIsOrdinary(Entity lane)
			=> m_CarLaneData.TryGetComponent(lane, out var carLane) && (carLane.m_Flags & CarLaneFlags.Unsafe) == 0 && !m_TlmEmergencyLanes.HasComponent(lane);

		/// <summary>The lane of an overlap, if it is an ordinary car lane.</summary>
		private bool TlmPasses(LaneOverlap overlap, out Lane other)
		{
			other = default;
			return TlmIsOrdinary(overlap.m_Other) && m_LaneData.TryGetComponent(overlap.m_Other, out other);
		}

		private static bool TlmIsThirdRoad(Lane way, Lane other)
			=> !TlmIsAtEnd(way, other.m_StartNode) || !TlmIsAtEnd(way, other.m_EndNode);

		private static bool TlmIsAtEnd(Lane way, PathNode place)
			=> place.OwnerEquals(way.m_StartNode) || place.OwnerEquals(way.m_EndNode);

		/// <summary>The game takes the side of a lane, and a line painted beside it, from the fixed
		/// width of the lane and level with its middle. On a road that is wider or narrower than its
		/// type, or leans to a side, this puts the four points of <paramref name="line"/> where that
		/// side of the lane is on the road's surface, each measured from the same point of
		/// <paramref name="lane"/>; a line between the middles of two lanes is there already. In a
		/// junction the first two points go by the road end nearest to where the lane begins and the
		/// others by the one nearest to where it ends.</summary>
		private void TlmOnSurface(Entity owner, Bezier4x3 lane, ref Bezier4x3 line)
		{
			if (!m_TlmReshaped) return;
			if (m_TlmEdgeGeometry.TryGetComponent(owner, out var road))
			{
				if (!TlmTypeWidth(owner, out float width) || RoadEndSection.IsPlain(road, width)) return;
				line.a = RoadEndSection.At(road, lane.a.xz).Fit(lane.a, line.a, width);
				line.b = RoadEndSection.At(road, lane.b.xz).Fit(lane.b, line.b, width);
				line.c = RoadEndSection.At(road, lane.c.xz).Fit(lane.c, line.c, width);
				line.d = RoadEndSection.At(road, lane.d.xz).Fit(lane.d, line.d, width);
				return;
			}
			if (!m_TlmConnectedEdges.TryGetBuffer(owner, out var edges)) return;
			if (TlmNearestRoadEnd(owner, edges, lane.a.xz, out var start, out float startWidth))
			{
				line.a = start.Fit(lane.a, line.a, startWidth);
				line.b = start.Fit(lane.b, line.b, startWidth);
			}
			if (TlmNearestRoadEnd(owner, edges, lane.d.xz, out var end, out float endWidth))
			{
				line.c = end.Fit(lane.c, line.c, endWidth);
				line.d = end.Fit(lane.d, line.d, endWidth);
			}
		}

		/// <summary>The same for the corners of a lane, by which the game finds the lane beside it:
		/// lanes that touch in the road type touch at any width and lean.</summary>
		private void TlmFitCorners(Entity owner, Bezier4x3 lane, ref float3 startRight, ref float3 startLeft, ref float3 endLeft, ref float3 endRight)
		{
			if (!m_TlmReshaped) return;
			var corners = new Bezier4x3(startRight, startLeft, endLeft, endRight);
			TlmOnSurface(owner, new Bezier4x3(lane.a, lane.a, lane.d, lane.d), ref corners);
			startRight = corners.a;
			startLeft = corners.b;
			endLeft = corners.c;
			endRight = corners.d;
		}

		/// <summary>The road end nearest to a place at a junction, and the width of its road type.
		/// False when it is level and of that width.</summary>
		private bool TlmNearestRoadEnd(Entity node, DynamicBuffer<ConnectedEdge> edges, float2 place, out RoadCrossSection section, out float typeWidth)
		{
			section = default;
			typeWidth = 0f;
			float nearest = float.MaxValue;
			for (int i = 0; i < edges.Length; i++)
			{
				Entity edge = edges[i].m_Edge;
				if (!m_EdgeData.TryGetComponent(edge, out var ends) || !m_TlmEdgeGeometry.TryGetComponent(edge, out var road)) continue;
				bool start = ends.m_Start == node;
				if ((!start && ends.m_End != node) || !TlmTypeWidth(edge, out float width)) continue;
				float2 left = start ? road.m_Start.m_Left.a.xz : road.m_End.m_Left.d.xz;
				float2 side = (start ? road.m_Start.m_Right.a.xz : road.m_End.m_Right.d.xz) - left;
				float t = math.saturate(math.dot(place - left, side) / math.max(0.0001f, math.lengthsq(side)));
				float distance = math.distancesq(place, left + side * t);
				if (distance >= nearest) continue;
				nearest = distance;
				typeWidth = width;
				section = start ? RoadEndSection.At(road.m_Start, 0f) : RoadEndSection.At(road.m_End, 1f);
			}
			return typeWidth > 0f && !section.IsPlain(typeWidth);
		}

		/// <summary>The width the game places the lanes of a road by (LaneSystem.CreateEdgeLane).</summary>
		private bool TlmTypeWidth(Entity edge, out float width)
		{
			width = 0f;
			if (!m_TlmCompositionData.TryGetComponent(edge, out var composition) || !m_PrefabCompositionData.TryGetComponent(composition.m_Edge, out var data)) return false;
			width = math.max(1f, data.m_Width);
			return true;
		}

		/// <summary>The way from the middle of a tick between parking spaces to its end, on the
		/// road's surface and as long as the lane is wide there; <paramref name="reach"/> is that way
		/// in the road type.</summary>
		private float3 TlmReach(Entity owner, in EdgeGeometry road, float3 middle, float2 reach)
		{
			var way = new float3(reach.x, 0f, reach.y);
			if (!m_TlmReshaped || !TlmTypeWidth(owner, out float width) || RoadEndSection.IsPlain(road, width)) return way;
			return RoadEndSection.At(road, middle.xz).Fit(default, way, width);
		}

		/// <summary>The player's setting (MarkingEdgeLine) for the road line a marking of
		/// <paramref name="owner"/> is about to be painted along, the boundary of the two lane
		/// corners. True: leave the marking out (hidden, or the restyled line was already painted
		/// at this corner). A restyled line gets <paramref name="prefab"/> swapped for its style's
		/// clone, and <paramref name="paint"/> has the look of its own, if any. A line without a setting on the edge follows the default for the road type
		/// (RoadTypeLineSystem), which the table has at the positions of the edge's own composition.
		/// An edge without settings costs one more test while no road type
		/// has a default.
		/// <paramref name="otherLane"/> is Entity.Null where a lane has no lane beside it (an outer
		/// edge, a strip of pavement without a lane): the game paints its edge line there, and that
		/// line takes settings and defaults like any other. Keep it so: road packs rely on it.</summary>
		private bool TlmEdgeLine(Entity owner, Entity lane, bool inverted, Entity otherLane, bool otherInverted, ref Entity prefab, ref bool restyledHere, ref LinePaint paint)
		{
			paint = default;
			bool own = m_TlmEdgeLines.TryGetBuffer(owner, out var lines) && lines.Length != 0;
			int2 slice = default;
			bool byType = m_TlmTypeLines.any && m_TlmCompositionData.TryGetComponent(owner, out var layout) && m_TlmTypeLines.slices.TryGetValue(layout.m_Edge, out slice);
			if (!own && !byType) return false;
			bool haveA = TlmBoundary(owner, lane, inverted, out float a);
			bool haveB = TlmBoundary(owner, otherLane, otherInverted, out float b);
			for (int i = 0; own && i < lines.Length; i++)
			{
				var line = lines[i];
				if (TlmMatches(line.lateralM, haveA, a, haveB, b)) return TlmDraw(line.mode, line.style, line.look, ref prefab, ref restyledHere, ref paint);
			}
			for (int i = slice.x; i < slice.y; i++)
			{
				var line = m_TlmTypeLines.lines[i];
				if (TlmMatches(line.lateralM, haveA, a, haveB, b)) return TlmDraw(line.mode, line.style, line.look, ref prefab, ref restyledHere, ref paint);
			}
			return false;
		}

		private static bool TlmMatches(float lateralM, bool haveA, float a, bool haveB, float b)
			=> (haveA && math.abs(lateralM - a) < MarkingEdgeLine.kMatchM) || (haveB && math.abs(lateralM - b) < MarkingEdgeLine.kMatchM);

		/// <summary>Carries out a setting or a default for a line; returns as
		/// <see cref="TlmEdgeLine"/> does. Game, and a mode this version does not know, leave the
		/// marking as the game paints it.</summary>
		private bool TlmDraw(MarkingEdgeLineMode mode, int style, MarkingLineLook look, ref Entity prefab, ref bool restyledHere, ref LinePaint paint)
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
					paint.style = style;
					paint.look = look;
					return false;
				default:
					return false;
			}
		}

		/// <summary>Leaves the look of its line on a painted lane, for LinePaintSystem; one that was
		/// painted before loses the look it had when the line has none any more. Not on the lanes of a
		/// preview: they show the line as its style draws it.</summary>
		private void TlmSetPaint(int jobIndex, Entity lane, bool isTemp, bool isNew, LinePaint paint)
		{
			if (isTemp) return;
			if (!paint.look.IsDefault) m_CommandBuffer.AddComponent(jobIndex, lane, paint);
			else if (!isNew && m_TlmLinePaints.HasComponent(lane)) m_CommandBuffer.RemoveComponent<LinePaint>(jobIndex, lane);
		}

		/// <summary>The strokes at the ends of a zigzag line that begins at its outer side, as lines of
		/// their own (LineEnds).</summary>
		private void TlmEndStrokes(int jobIndex, ref int laneIndex, Entity owner, LaneBuffer laneBuffer, Curve line, float2 startTangent, float2 endTangent, bool isHidden, bool isTemp, Temp ownerTemp, LinePaint paint)
		{
			if (isTemp || !LineEnds.Has(paint.style, paint.look)) return;
			Entity solid = m_TlmLineStyles.Get((int)MarkingStyle.Solid);
			if (!TlmUsable(solid)) return;
			LineEnds.Get(line.m_Bezier, paint.look, out var atStart, out var atEnd);
			var stroke = new LinePaint { style = (int)MarkingStyle.Solid, look = LineEnds.LookOf(paint.look) };
			CreateSecondaryLane(jobIndex, ref laneIndex, owner, solid, laneBuffer, new Curve { m_Bezier = atStart, m_Length = MathUtils.Length(atStart) }, startTangent, endTangent, 0f, isHidden, isTemp, ownerTemp, stroke);
			CreateSecondaryLane(jobIndex, ref laneIndex, owner, solid, laneBuffer, new Curve { m_Bezier = atEnd, m_Length = MathUtils.Length(atEnd) }, startTangent, endTangent, 0f, isHidden, isTemp, ownerTemp, stroke);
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
	}
}
