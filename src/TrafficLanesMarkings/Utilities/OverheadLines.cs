using System.Collections.Generic;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using ObjectSubLane = Game.Prefabs.SubLane;
using SubLane = Game.Net.SubLane;
using SubObject = Game.Objects.SubObject;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// Tells the overhead wires of tracks, and the poles that hold them, from the other lanes and
    /// objects of a road. The wires are lanes that hang on a track lane (its Auxiliary Lanes
    /// component): the one a vehicle touches has the utility type of a power line, the one above it
    /// that of a catenary. So a power line counts only when a track lane brings it along; those in the
    /// ground below every road do not. The short hangers between the two are lines the game draws
    /// where both are (Secondary Lane component). A pole is an object with a place for one of these
    /// wires. Main thread.
    /// </summary>
    internal sealed class OverheadLines
    {
        private readonly EntityManager _em;
        private readonly EntityQuery _trackLanes;
        private readonly HashSet<Entity> _wires = new HashSet<Entity>();
        // By the prefab of an object, whether it is a pole.
        private readonly Dictionary<Entity, bool> _poles = new Dictionary<Entity, bool>();
        private int _readCount = -1;

        /// <summary>For the system's GetEntityQuery.</summary>
        public static EntityQueryDesc Query => new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<TrackLaneData>(), ComponentType.ReadOnly<AuxiliaryNetLane>() },
        };

        /// <param name="trackLanes">Made from <see cref="Query"/>.</param>
        public OverheadLines(EntityManager em, EntityQuery trackLanes)
        {
            _em = em;
            _trackLanes = trackLanes;
        }

        /// <summary>Reads the installed track lanes again when their number changed, as when a pack
        /// adds some. Call before a round of questions.</summary>
        public void Refresh()
        {
            int count = _trackLanes.CalculateEntityCount();
            if (count == _readCount) return;
            _readCount = count;
            _wires.Clear();
            _poles.Clear();
            using var tracks = _trackLanes.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < tracks.Length; i++)
            {
                var hanging = _em.GetBuffer<AuxiliaryNetLane>(tracks[i], isReadOnly: true);
                for (int k = 0; k < hanging.Length; k++)
                    if (IsOverhead(hanging[k].m_Prefab)) AddWire(hanging[k].m_Prefab);
            }
        }

        private bool IsOverhead(Entity lane)
            => _em.HasComponent<UtilityLaneData>(lane)
               && (_em.GetComponentData<UtilityLaneData>(lane).m_UtilityTypes & (UtilityTypes.LowVoltageLine | UtilityTypes.Catenary)) != 0;

        private void AddWire(Entity wire)
        {
            if (!_wires.Add(wire) || !_em.HasBuffer<SecondaryNetLane>(wire)) return;
            var between = _em.GetBuffer<SecondaryNetLane>(wire, isReadOnly: true);
            for (int i = 0; i < between.Length; i++) _wires.Add(between[i].m_Lane);
        }

        public bool IsWire(Entity lane) => _em.HasComponent<PrefabRef>(lane) && _wires.Contains(_em.GetComponentData<PrefabRef>(lane).m_Prefab);

        public bool IsPole(Entity entity)
        {
            if (!_em.HasComponent<PrefabRef>(entity)) return false;
            Entity prefab = _em.GetComponentData<PrefabRef>(entity).m_Prefab;
            if (_poles.TryGetValue(prefab, out bool isPole)) return isPole;
            isPole = HoldsWire(prefab);
            _poles.Add(prefab, isPole);
            return isPole;
        }

        private bool HoldsWire(Entity prefab)
        {
            if (_em.HasComponent<UtilityObjectData>(prefab) && (_em.GetComponentData<UtilityObjectData>(prefab).m_UtilityTypes & UtilityTypes.Catenary) != 0) return true;
            if (!_em.HasBuffer<ObjectSubLane>(prefab)) return false;
            var lanes = _em.GetBuffer<ObjectSubLane>(prefab, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
                if (_wires.Contains(lanes[i].m_Prefab)) return true;
            return false;
        }

        /// <summary>Whether a road or track has overhead wires or poles.</summary>
        public bool HasAny(Entity edge)
        {
            if (_em.HasBuffer<SubLane>(edge))
            {
                var lanes = _em.GetBuffer<SubLane>(edge, isReadOnly: true);
                for (int i = 0; i < lanes.Length; i++)
                    if (IsWire(lanes[i].m_SubLane)) return true;
            }
            if (!_em.HasBuffer<SubObject>(edge)) return false;
            var objects = _em.GetBuffer<SubObject>(edge, isReadOnly: true);
            for (int i = 0; i < objects.Length; i++)
                if (IsPole(objects[i].m_SubObject)) return true;
            return false;
        }
    }
}
