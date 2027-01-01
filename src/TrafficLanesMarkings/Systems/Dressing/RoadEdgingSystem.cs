using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Utilities;
using Edge = Game.Net.Edge;
using SubLane = Game.Net.SubLane;
using UtilityLane = Game.Net.UtilityLane;

namespace TrafficLanesMarkings.Systems.Dressing
{
    /// <summary>
    /// Puts up the guardrails and fences the player chose for a side of a road
    /// (<see cref="RoadDressing"/> of the kind Edging). They are lanes of the game with the model's
    /// mesh, which it bends along the road, up and down with it, and repeats at the model's own
    /// length, as it does with the fences the player draws. Each belongs to the road and has the
    /// mark of its painted lines (SecondaryLane): those lanes are taken away and made anew each time
    /// the game rebuilds the road, so they go with the road and, when the mod is gone, at its next
    /// rebuild; the route planner does not know them.
    ///
    /// SecondaryLaneSystem has taken the old ones away at the end of Modification4B. This runs
    /// before the other systems of Modification5, like <see cref="DressedLightSystem"/>, so
    /// SecondaryLaneReferencesSystem lists the new ones with the road in the same frame.
    ///
    /// Where they run is worked out in <see cref="RoadEdgeCurves"/>. A side with a sound barrier has
    /// none, as in Highway Guardrails. Where a driveway or a path to a building crosses the side,
    /// the game leaves a gap, as it does in the fences round its buildings
    /// (UtilityLaneFlags.CutForTraffic, OverrideSystem).
    /// </summary>
    public partial class RoadEdgingSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // As many path slots as one side can need: four pieces of three.
        private const int kSlotsPerSide = 12;

        private EntityQuery _updatedRoadQuery;
        private EdgingModels _models;
        private ComponentLookup<NetPieceData> _pieces;
        private readonly List<Bezier4x3> _curves = new List<Bezier4x3>();
        private readonly List<Bezier4x2> _crossing = new List<Bezier4x2>();
        private readonly List<Entity> _old = new List<Entity>();

        /// <summary>The installed guardrails and fences.</summary>
        public EdgingModels Models => _models;

        protected override void OnCreate()
        {
            base.OnCreate();
            _models = new EdgingModels(EntityManager, World.GetOrCreateSystemManaged<PrefabSystem>(), GetEntityQuery(EdgingModels.Query), GetEntityQuery(EdgingModels.FenceQuery));
            _pieces = GetComponentLookup<NetPieceData>(isReadOnly: true);
            _updatedRoadQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<RoadDressing>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            RequireForUpdate(_updatedRoadQuery);
        }

        protected override void OnUpdate()
        {
            _pieces.Update(this);
            using var roads = _updatedRoadQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < roads.Length; i++)
            {
                bool left = RoadDressingUtils.TryGetEdging(EntityManager, roads[i], RoadSides.Left, out RoadDressing onLeft);
                bool right = RoadDressingUtils.TryGetEdging(EntityManager, roads[i], RoadSides.Right, out RoadDressing onRight);
                if ((!left && !right) || RoadDressingUtils.GetRefusal(EntityManager, roads[i]) != RoadDressingRefusal.None) continue;
                RemoveOld(roads[i]);
                CollectCrossing(roads[i]);
                if (left) Build(roads[i], onLeft, isLeft: true);
                if (right) Build(roads[i], onRight, isLeft: false);
            }
        }

        /// <summary>Those that are still there: the road was tagged after the game had looked at its
        /// lanes in this frame.</summary>
        private void RemoveOld(Entity road)
        {
            _old.Clear();
            var lanes = EntityManager.GetBuffer<SubLane>(road, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if (EntityManager.Exists(lane) && !EntityManager.HasComponent<Deleted>(lane) && EdgingModels.IsEdging(EntityManager, lane)
                    // Not one of a line the player drew.
                    && !EntityManager.HasComponent<LineObject>(lane)) _old.Add(lane);
            }
            for (int i = 0; i < _old.Count; i++) RoadObjects.Remove(EntityManager, _old[i]);
        }

        /// <summary>The driveways and paths that leave the road at its sides.</summary>
        private void CollectCrossing(Entity road)
        {
            _crossing.Clear();
            var lanes = EntityManager.GetBuffer<SubLane>(road, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if (RoadObjects.IsSideConnection(EntityManager, lane)) _crossing.Add(EntityManager.GetComponentData<Curve>(lane).m_Bezier.xz);
            }
        }

        private void Build(Entity road, in RoadDressing edging, bool isLeft)
        {
            RoadSides side = isLeft ? RoadSides.Left : RoadSides.Right;
            if ((SoundBarriers.Get(EntityManager, road) & side) != 0) return;
            Entity model = _models.Find(edging);
            if (model == Entity.Null)
            {
                log.Debug($"road dressing: '{edging.modelName}' is not installed, edge {road.Index} has nothing on its {side} side");
                return;
            }
            _curves.Clear();
            RoadEdgeCurves.Collect(EntityManager, road, isLeft, _curves);
            float height = SurfaceHeight(road, isLeft);
            int slot = MarkingSublanes.kEdgingSlotBase + (isLeft ? 0 : kSlotsPerSide);
            for (int i = 0; i < _curves.Count; i++)
            {
                Bezier4x3 curve = _curves[i];
                curve.y += height;
                // The model faces the road from both sides.
                Make(road, model, isLeft ? curve : MathUtils.Invert(curve), slot + i * 3);
            }
            log.Debug($"road dressing: edge {road.Index}: {_curves.Count} pieces of '{edging.modelName}' on the {side} side");
        }

        /// <summary>How high the surface is there, a sidewalk for example, above the line the game
        /// builds the road's edge along.</summary>
        private float SurfaceHeight(Entity road, bool isLeft)
        {
            var geometry = EntityManager.GetComponentData<EdgeGeometry>(road);
            Entity composition = EntityManager.GetComponentData<Composition>(road).m_Edge;
            if (!EntityManager.HasBuffer<NetCompositionPiece>(composition)) return 0f;
            float3 middle = MathUtils.Position(MathUtils.Lerp(geometry.m_Start.m_Left, geometry.m_Start.m_Right, RoadEdgeCurves.Share(geometry, isLeft)), 0.5f);
            return NetUtils.TryGetSurfaceHeight(geometry, EntityManager.GetComponentData<NetCompositionData>(composition),
                EntityManager.GetBuffer<NetCompositionPiece>(composition, isReadOnly: true), ref _pieces, middle, out float height) ? height - middle.y : 0f;
        }

        private void Make(Entity road, Entity model, Bezier4x3 curve, int slot)
        {
            Entity lane = RoadObjects.MakeLane(EntityManager, road, model, curve, slot);
            if (EntityManager.HasComponent<UtilityLane>(lane) && IsCrossed(curve.xz))
                EntityManager.SetComponentData(lane, new UtilityLane { m_Flags = UtilityLaneFlags.CutForTraffic });
        }

        private bool IsCrossed(Bezier4x2 curve)
        {
            for (int i = 0; i < _crossing.Count; i++)
                if (MathUtils.Intersect(curve, _crossing[i], out float2 _, 3)) return true;
            return false;
        }
    }
}
