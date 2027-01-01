using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// The junctions, roads and buildings near the camera that the player changed with one tool,
    /// nearest first, for the tool's persistent overlay. In the underground view only junctions and
    /// roads below the ground. Searched again every half second and when the camera has moved, so an
    /// entity in the list can be gone by now.
    /// </summary>
    internal sealed class NearbyChanges
    {
        private const float kMaxDistance = 500f;
        private const float kRefreshSeconds = 0.5f;
        private const float kRefreshCameraMove = 25f;

        private readonly Predicate<Entity> _isChanged;
        private readonly int _max;
        private readonly List<(float distanceSq, Entity entity)> _near = new List<(float, Entity)>();
        private readonly List<Entity> _entities = new List<Entity>();
        private float3 _center;
        private float _nextTime;
        private bool _underground;

        public IReadOnlyList<Entity> Entities => _entities;

        /// <param name="isChanged">Whether an entity of the query has something of the player's.
        /// Asked only for those that are near enough.</param>
        /// <param name="max">At most this many, the nearest.</param>
        public NearbyChanges(Predicate<Entity> isChanged, int max)
        {
            _isChanged = isChanged;
            _max = max;
        }

        /// <summary>Returns true when the list was made anew.</summary>
        public bool Refresh(EntityManager em, EntityQuery query, float3 cameraPosition)
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            bool underground = TLMToolSystemBase.IsUndergroundShown;
            if (now < _nextTime && underground == _underground
                && math.distancesq(cameraPosition, _center) <= kRefreshCameraMove * kRefreshCameraMove) return false;
            _underground = underground;
            _nextTime = now + kRefreshSeconds;
            _center = cameraPosition;
            _near.Clear();
            _entities.Clear();
            using (var found = query.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < found.Length; i++)
                {
                    if (!TryGetPosition(em, found[i], out float3 position)) continue;
                    float distanceSq = math.distancesq(position, cameraPosition);
                    if (distanceSq <= kMaxDistance * kMaxDistance && IsInView(em, found[i]) && _isChanged(found[i])) _near.Add((distanceSq, found[i]));
                }
            }
            _near.Sort((a, b) => a.distanceSq.CompareTo(b.distanceSq));
            for (int i = 0; i < _near.Count && i < _max; i++) _entities.Add(_near[i].entity);
            return true;
        }

        // A building has roads of both kinds: whoever draws them asks for each.
        private static bool IsInView(EntityManager em, Entity entity)
            => em.HasComponent<Game.Objects.Transform>(entity) || TLMToolSystemBase.IsInView(em, entity);

        private static bool TryGetPosition(EntityManager em, Entity entity, out float3 position)
        {
            position = default;
            if (em.HasComponent<Node>(entity)) position = em.GetComponentData<Node>(entity).m_Position;
            else if (em.HasComponent<Curve>(entity)) position = MathUtils.Position(em.GetComponentData<Curve>(entity).m_Bezier, 0.5f);
            else if (em.HasComponent<Game.Objects.Transform>(entity)) position = em.GetComponentData<Game.Objects.Transform>(entity).m_Position;
            else return false;
            return true;
        }
    }
}
