using System.Collections.Generic;
using Colossal.Entities;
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
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Keeps a building from building a road again that the player unlocked (Edit Network,
    /// Unlock). When its construction ends, when it levels up or when its asset is changed, the
    /// game orders all roads of the asset anew, one definition each (BuildingConstructionSystem
    /// and ReplacePrefabSystem, CreateSubNet), whatever is there. This looks at these definitions
    /// in the next frame, before the game builds from them, and takes out what runs where an
    /// unlocked road ran (<see cref="UnlockedRoad"/>). A road the player had cut in two and
    /// unlocked in part is built for the other part only.
    ///
    /// A road that is built and met an unlocked one gets the same junction again: the game lets go
    /// of such a node but would put a second one on top of it.
    /// </summary>
    public partial class UnlockedRoadSystem : GameSystemBase
    {
        // How far, seen from above, two roads or ends may be apart to be the same, in metres.
        private const float kSamePlace = 1f;
        // A rest shorter than this comes from ends that do not meet exactly.
        private const float kShortestRest = 4f;
        // The range to look for a junction in; the ground there may lie higher or lower than the
        // asset says.
        private const float kNodeRange = 50f;

        private Game.Net.SearchSystem _netSearchSystem;
        private EntityQuery _definitionQuery;
        // The unlocked roads of the building at hand, in the world.
        private readonly List<Bezier4x3> _unlocked = new List<Bezier4x3>();
        // The stretches of the road at hand that are still to be built.
        private readonly List<Bounds1> _rest = new List<Bounds1>();
        private readonly List<Entity> _nearby = new List<Entity>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _netSearchSystem = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            _definitionQuery = GetEntityQuery(ComponentType.ReadOnly<CreationDefinition>(), ComponentType.ReadOnly<NetCourse>(), ComponentType.ReadOnly<Updated>());
            RequireForUpdate(_definitionQuery);
            RequireForUpdate(GetEntityQuery(ComponentType.ReadOnly<UnlockedRoad>(), ComponentType.Exclude<Deleted>()));
        }

        /// <summary>Notes on the building that the road is no longer one it builds.</summary>
        public static void Remember(EntityManager em, Entity road)
        {
            Entity owner = em.GetComponentData<Owner>(road).m_Owner;
            if (!em.TryGetComponent(owner, out Game.Objects.Transform transform)) return;
            var toLocal = Game.Objects.ObjectUtils.InverseTransform(transform);
            var curve = em.GetComponentData<Curve>(road).m_Bezier;
            var local = new Bezier4x3(
                Game.Objects.ObjectUtils.WorldToLocal(toLocal, curve.a), Game.Objects.ObjectUtils.WorldToLocal(toLocal, curve.b),
                Game.Objects.ObjectUtils.WorldToLocal(toLocal, curve.c), Game.Objects.ObjectUtils.WorldToLocal(toLocal, curve.d));
            var unlocked = em.HasBuffer<UnlockedRoad>(owner) ? em.GetBuffer<UnlockedRoad>(owner) : em.AddBuffer<UnlockedRoad>(owner);
            unlocked.Add(new UnlockedRoad { curve = local });
        }

        protected override void OnUpdate()
        {
            using (var definitions = _definitionQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < definitions.Length; i++)
                {
                    var creation = EntityManager.GetComponentData<CreationDefinition>(definitions[i]);
                    if ((creation.m_Flags & CreationFlags.Permanent) == 0 || creation.m_Original != Entity.Null || creation.m_Owner == Entity.Null
                        || !EntityManager.HasComponent<RoadData>(creation.m_Prefab)
                        || !EntityManager.TryGetComponent(creation.m_Owner, out Game.Objects.Transform transform)
                        || !EntityManager.TryGetBuffer(creation.m_Owner, true, out DynamicBuffer<UnlockedRoad> unlocked)) continue;
                    _unlocked.Clear();
                    for (int j = 0; j < unlocked.Length; j++)
                        _unlocked.Add(Game.Objects.ObjectUtils.LocalToWorld(transform.m_Position, transform.m_Rotation, unlocked[j].curve));
                    LeaveOut(definitions[i]);
                }
            }
        }

        private void LeaveOut(Entity definition)
        {
            var course = EntityManager.GetComponentData<NetCourse>(definition);
            _rest.Clear();
            _rest.Add(new Bounds1(0f, 1f));
            for (int i = 0; i < _unlocked.Count; i++)
                if (RunsAlong(course.m_Curve, _unlocked[i], out Bounds1 stretch)) TakeOut(stretch, course.m_Length);
            if (_rest.Count == 0)
            {
                EntityManager.DestroyEntity(definition);
                return;
            }
            for (int i = 0; i < _rest.Count; i++)
            {
                Entity target = i == 0 ? definition : EntityManager.Instantiate(definition);
                EntityManager.SetComponentData(target, Join(Cut(course, _rest[i])));
            }
        }

        /// <summary>Whether the unlocked road covers a stretch of the road, and which. Only seen
        /// from above: the game fits a road on the ground to the terrain.</summary>
        private static bool RunsAlong(Bezier4x3 road, Bezier4x3 unlocked, out Bounds1 stretch)
        {
            float start = MathUtils.Distance(road.xz, unlocked.a.xz, out float startAt);
            float middle = MathUtils.Distance(road.xz, MathUtils.Position(unlocked, 0.5f).xz, out _);
            float end = MathUtils.Distance(road.xz, unlocked.d.xz, out float endAt);
            stretch = new Bounds1(math.min(startAt, endAt), math.max(startAt, endAt));
            return math.max(middle, math.max(start, end)) <= kSamePlace;
        }

        private void TakeOut(Bounds1 stretch, float length)
        {
            for (int i = _rest.Count - 1; i >= 0; i--)
            {
                var rest = _rest[i];
                if (stretch.max <= rest.min || stretch.min >= rest.max) continue;
                _rest.RemoveAt(i);
                if ((rest.max - stretch.max) * length >= kShortestRest) _rest.Insert(i, new Bounds1(stretch.max, rest.max));
                if ((stretch.min - rest.min) * length >= kShortestRest) _rest.Insert(i, new Bounds1(rest.min, stretch.min));
            }
        }

        private static NetCourse Cut(NetCourse course, Bounds1 stretch)
        {
            if (stretch.min <= 0f && stretch.max >= 1f) return course;
            var curve = MathUtils.Cut(course.m_Curve, stretch);
            var whole = course;
            if (stretch.min > 0f) course.m_StartPosition = CutEnd(course.m_StartPosition, whole, stretch.min, curve.a, MathUtils.StartTangent(curve));
            if (stretch.max < 1f) course.m_EndPosition = CutEnd(course.m_EndPosition, whole, stretch.max, curve.d, MathUtils.EndTangent(curve));
            course.m_Curve = curve;
            course.m_Length = MathUtils.Length(curve);
            return course;
        }

        private static CoursePos CutEnd(CoursePos end, NetCourse whole, float at, float3 position, float3 tangent)
        {
            end.m_Position = position;
            end.m_Rotation = NetUtils.GetNodeRotation(tangent);
            end.m_Elevation = math.lerp(whole.m_StartPosition.m_Elevation, whole.m_EndPosition.m_Elevation, at);
            if (whole.m_StartPosition.m_ParentMesh != whole.m_EndPosition.m_ParentMesh) end.m_ParentMesh = -1;
            return end;
        }

        private NetCourse Join(NetCourse course)
        {
            course.m_StartPosition = JoinEnd(course.m_StartPosition);
            course.m_EndPosition = JoinEnd(course.m_EndPosition);
            return course;
        }

        /// <summary>Ties the end to the junction an unlocked road still has there. A definition
        /// that builds at once uses the node it names as it is (GenerateEdgesSystem.TryGetNode).</summary>
        private CoursePos JoinEnd(CoursePos end)
        {
            if (!_unlocked.Exists(road => IsSamePlace(road.a, end.m_Position) || IsSamePlace(road.d, end.m_Position))) return end;
            NearbyNets.Collect(_netSearchSystem, end.m_Position, kNodeRange, _nearby);
            for (int i = 0; i < _nearby.Count; i++)
            {
                Entity node = _nearby[i];
                if (!EntityManager.TryGetComponent(node, out Node place) || !IsSamePlace(place.m_Position, end.m_Position)
                    || !EntityManager.HasComponent<Road>(node) || EntityManager.HasComponent<Deleted>(node)
                    || (EntityManager.TryGetComponent(node, out Owner owner) && owner.m_Owner != Entity.Null)) continue;
                end.m_Entity = node;
                end.m_Position = place.m_Position;
                return end;
            }
            return end;
        }

        private static bool IsSamePlace(float3 a, float3 b) => math.distance(a.xz, b.xz) <= kSamePlace;
    }
}
