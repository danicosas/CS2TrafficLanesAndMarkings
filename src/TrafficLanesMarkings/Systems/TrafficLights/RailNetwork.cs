using System;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Edge = Game.Net.Edge;
using SubLane = Game.Net.SubLane;
using TrackLane = Game.Net.TrackLane;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>A track with the way a train runs over it: forward is from the start of the
    /// lane's curve to its end. A track that is driven both ways has both.</summary>
    public struct DirectedTrack : IEquatable<DirectedTrack>
    {
        public Entity lane;
        public bool forward;

        public DirectedTrack(Entity lane, bool forward)
        {
            this.lane = lane;
            this.forward = forward;
        }

        public bool Equals(DirectedTrack other) => lane == other.lane && forward == other.forward;

        public override bool Equals(object other) => other is DirectedTrack track && Equals(track);

        public override int GetHashCode() => lane.GetHashCode() * 2 + (forward ? 1 : 0);
    }

    /// <summary>
    /// The train and metro tracks as trains run over them: which track follows on which, and where
    /// they branch, meet and cross. The game keeps no such list. Two lanes are joined where the one
    /// ends on the path node the other starts on (as in NetUtils.FindConnectedLane, which stops at
    /// the first it finds). Looked up in jobs; its system creates the lookups and updates them.
    /// Tracks that trams share with cars are not part of it.
    /// </summary>
    public struct RailNetwork
    {
        [ReadOnly] public ComponentLookup<Lane> m_LaneData;
        [ReadOnly] public ComponentLookup<TrackLane> m_TrackLaneData;
        [ReadOnly] public ComponentLookup<EdgeLane> m_EdgeLaneData;
        [ReadOnly] public ComponentLookup<Curve> m_CurveData;
        [ReadOnly] public ComponentLookup<Owner> m_OwnerData;
        [ReadOnly] public ComponentLookup<Edge> m_EdgeData;
        [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefData;
        [ReadOnly] public ComponentLookup<TrackLaneData> m_PrefabTrackData;
        [ReadOnly] public BufferLookup<ConnectedEdge> m_ConnectedEdges;
        [ReadOnly] public BufferLookup<SubLane> m_SubLanes;
        [ReadOnly] public BufferLookup<LaneOverlap> m_LaneOverlaps;

        private const TrackLaneFlags kPoints = TrackLaneFlags.Switch | TrackLaneFlags.DoubleSwitch | TrackLaneFlags.DiamondCrossing;
        private const OverlapFlags kMerges = OverlapFlags.MergeStart | OverlapFlags.MergeEnd | OverlapFlags.MergeMiddleStart | OverlapFlags.MergeMiddleEnd;

        public void Update(SystemBase system)
        {
            m_LaneData.Update(system);
            m_TrackLaneData.Update(system);
            m_EdgeLaneData.Update(system);
            m_CurveData.Update(system);
            m_OwnerData.Update(system);
            m_EdgeData.Update(system);
            m_PrefabRefData.Update(system);
            m_PrefabTrackData.Update(system);
            m_ConnectedEdges.Update(system);
            m_SubLanes.Update(system);
            m_LaneOverlaps.Update(system);
        }

        /// <summary>Whether the lane is a train or metro track.</summary>
        public bool IsRail(Entity lane)
            => m_TrackLaneData.HasComponent(lane) && m_PrefabRefData.TryGetComponent(lane, out PrefabRef prefab)
               && m_PrefabTrackData.TryGetComponent(prefab.m_Prefab, out TrackLaneData track) && TrainCrossing.IsTrain(track.m_TrackTypes);

        /// <summary>Whether trains run over the lane in this direction.</summary>
        public bool CanRun(DirectedTrack track) => track.forward || Has(track.lane, TrackLaneFlags.Twoway);

        /// <summary>A track along the platforms of a station.</summary>
        public bool IsStation(Entity lane) => Has(lane, TrackLaneFlags.Station);

        /// <summary>A track that lies on a road or track, not inside a junction.</summary>
        public bool IsOpenTrack(Entity lane) => m_EdgeLaneData.HasComponent(lane);

        public float Length(Entity lane) => m_CurveData.TryGetComponent(lane, out Curve curve) ? curve.m_Length : 0f;

        /// <summary>Whether tracks branch or cross on the lane.</summary>
        public bool HasPoints(Entity lane)
        {
            if (Has(lane, kPoints)) return true;
            if (!m_LaneOverlaps.TryGetBuffer(lane, out DynamicBuffer<LaneOverlap> overlaps)) return false;
            for (int i = 0; i < overlaps.Length; i++)
                if (IsCrossing(overlaps[i])) return true;
            return false;
        }

        /// <summary>Whether the other lane is a track that crosses this one, and does not run into
        /// it or out of it.</summary>
        public bool IsCrossing(in LaneOverlap overlap) => (overlap.m_Flags & kMerges) == 0 && IsRail(overlap.m_Other);

        /// <summary>Whether a train does not stop on the lane but reserves on beyond it: a track that
        /// is driven both ways, points and crossings (as in TrainNavigationSystem.
        /// FillNavigationPaths, TrainNavigationSystem.cs:331-333).</summary>
        public bool IsKeptClear(Entity lane)
            => Has(lane, TrackLaneFlags.Twoway | TrackLaneFlags.Switch | TrackLaneFlags.DiamondCrossing | TrackLaneFlags.CrossingTraffic)
               && !Has(lane, TrackLaneFlags.MergingTraffic);

        private bool Has(Entity lane, TrackLaneFlags flags)
            => m_TrackLaneData.TryGetComponent(lane, out TrackLane track) && (track.m_Flags & flags) != 0;

        /// <summary>The junction at the far end of a track, or the road or track itself when the lane
        /// ends on the way.</summary>
        public Entity PlaceAhead(DirectedTrack track) => PlaceAt(track.lane, track.forward);

        private Entity PlaceAt(Entity lane, bool laneEnd)
        {
            Entity owner = m_OwnerData.TryGetComponent(lane, out Owner ownerData) ? ownerData.m_Owner : Entity.Null;
            if (!m_EdgeLaneData.TryGetComponent(lane, out EdgeLane edgeLane) || !m_EdgeData.TryGetComponent(owner, out Edge edge)) return owner;
            float delta = laneEnd ? edgeLane.m_EdgeDelta.y : edgeLane.m_EdgeDelta.x;
            return delta == 0f ? edge.m_Start : delta == 1f ? edge.m_End : owner;
        }

        /// <summary>Fills <paramref name="into"/> with the tracks a train can go on to from this one,
        /// or, without <paramref name="ahead"/>, with those it can have come from. A way that would
        /// have it turn round on the spot is none: two platform tracks that end on one point are
        /// joined there too.</summary>
        public void Collect(DirectedTrack track, bool ahead, ref NativeList<DirectedTrack> into)
        {
            into.Clear();
            if (!m_LaneData.TryGetComponent(track.lane, out Lane lane)) return;
            bool laneEnd = track.forward == ahead;
            PathNode joint = laneEnd ? lane.m_EndNode : lane.m_StartNode;
            float3 heading = Heading(track, laneEnd);
            Entity place = PlaceAt(track.lane, laneEnd);
            Entity own = m_OwnerData.TryGetComponent(track.lane, out Owner owner) ? owner.m_Owner : Entity.Null;

            AddJoined(place, track.lane, joint, heading, ahead, ref into);
            if (!m_ConnectedEdges.TryGetBuffer(place, out DynamicBuffer<ConnectedEdge> edges)) return;
            for (int i = 0; i < edges.Length; i++)
                if (edges[i].m_Edge != own) AddJoined(edges[i].m_Edge, track.lane, joint, heading, ahead, ref into);
        }

        private void AddJoined(Entity place, Entity lane, PathNode joint, float3 heading, bool ahead, ref NativeList<DirectedTrack> into)
        {
            if (!m_SubLanes.TryGetBuffer(place, out DynamicBuffer<SubLane> lanes)) return;
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity other = lanes[i].m_SubLane;
                if (other == lane || !IsRail(other) || !m_LaneData.TryGetComponent(other, out Lane otherLane)) continue;
                bool atStart = otherLane.m_StartNode.Equals(joint);
                if (!atStart && !otherLane.m_EndNode.Equals(joint)) continue;
                var track = new DirectedTrack(other, atStart == ahead);
                if (CanRun(track) && math.dot(heading, Heading(track, !atStart)) >= 0f) into.Add(track);
            }
        }

        /// <summary>Which way a train points at one end of the lane; 0 when the lane has no
        /// length.</summary>
        private float3 Heading(DirectedTrack track, bool laneEnd)
        {
            if (!m_CurveData.TryGetComponent(track.lane, out Curve curve)) return float3.zero;
            float3 tangent = math.normalizesafe(MathUtils.Tangent(curve.m_Bezier, laneEnd ? 1f : 0f));
            return track.forward ? tangent : -tangent;
        }
    }
}
