using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;
using Node = Game.Net.Node;
using PedestrianLane = Game.Net.PedestrianLane;
using SubLane = Game.Net.SubLane;
using SubObject = Game.Objects.SubObject;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.Signs
{
    /// <summary>
    /// Works out the street names at a junction. As the mod Maestro Dynamic Street Sign places them: at
    /// the corners where the game puts its own street sign, which shows the same made-up name
    /// everywhere, on the pavement between the two streets, with a plate along each of them; and on
    /// the traffic lights that carry street names in that mod. A junction where the game has neither
    /// gets its sign at the first corner that has a pavement.
    ///
    /// One corner for each junction, two that lie opposite each other, or all of them, by the option
    /// for how many signs there are. Main thread only.
    /// </summary>
    internal sealed class StreetSignPlanner
    {
        private const float kPlateHeight = 0.2f;
        private const float kPlateBottom = 2.3f;
        private const float kPostTop = 2.55f;
        private const float kPost = 0.06f;
        // Around the post, and above and below it: no lane may come this near.
        private const float kPostRoom = 0.15f;
        private const float kBelow = 1f;
        // Metres from the junction at which a street's direction is taken.
        private const float kAway = 20f;
        // The cosine of the angle between a corner and the pavement that counts as being there.
        private const float kSameCorner = 0.7f;
        // What the lights with a place for street names are called, after EU_ or NA_.
        private static readonly string[] s_Lights = { "TrafficLightCarCrosswalkLeft02", "TrafficLightCarCrosswalkRight02" };

        private enum Carrier : byte
        {
            None,
            /// <summary>The game's own street sign.</summary>
            Post,
            /// <summary>A traffic light.</summary>
            Light,
        }

        private struct Street
        {
            public string name;
            public float2 away;
            /// <summary>Radians round the junction.</summary>
            public float angle;
        }

        private struct Corner
        {
            /// <summary>The streets on both sides of it, by their places in the list.</summary>
            public int first;
            public int second;
            public Carrier carrier;
            public float3 position;
            public float2 direction;
        }

        private readonly EntityManager _em;
        private readonly PrefabSystem _prefabSystem;
        private readonly SignRoads _roads;
        private readonly SignLayout _layout;
        private readonly SignGround _ground;
        private readonly Dictionary<Entity, Carrier> _carriers = new Dictionary<Entity, Carrier>();

        // Scratch, reused.
        private readonly List<Entity> _connected = new List<Entity>();
        private readonly List<Street> _streets = new List<Street>();
        private readonly List<Corner> _corners = new List<Corner>();
        private readonly List<RoadSignEdit> _edits = new List<RoadSignEdit>();

        /// <param name="roads">Not the one the highway signs use: what is read here is no matter of
        /// theirs.</param>
        public StreetSignPlanner(EntityManager em, PrefabSystem prefabSystem, SignRoads roads, SignLayout layout, SignGround ground)
        {
            _em = em;
            _prefabSystem = prefabSystem;
            _roads = roads;
            _layout = layout;
            _ground = ground;
        }

        /// <summary>After a load, which can bring other packs.</summary>
        public void Forget() => _carriers.Clear();

        /// <param name="replaced">Gets the game's street signs that TLM's stand for.</param>
        public void Plan(Entity node, in SignOptions options, List<RoadSign> result, List<Entity> replaced)
        {
            _roads.Forget();
            if (!CollectStreets(node)) return;
            float3 middle = _em.GetComponentData<Node>(node).m_Position;
            CollectCorners(node, middle, replaced);
            if (_corners.Count == 0) return;
            int most = options.density == TLMSetting.SignDensityEnum.Few ? 1 : options.density == TLMSetting.SignDensityEnum.Normal ? 2 : _corners.Count;
            Choose(most);
            for (int i = 0; i < _corners.Count; i++) Place(node, _corners[i], result);
        }

        /// <summary>The streets that meet here, going round. False when they do not have two names
        /// between them.</summary>
        private bool CollectStreets(Entity node)
        {
            _streets.Clear();
            _roads.RoadsAt(node, _connected);
            bool differ = false;
            string known = null;
            for (int i = 0; i < _connected.Count; i++)
            {
                float2 away = _roads.Away(node, _connected[i], kAway);
                // A highway has signs of its own.
                string name = _roads.IsHighway(_connected[i]) ? null : _roads.NameOf(_connected[i]);
                if (name != null)
                {
                    differ |= known != null && known != name;
                    known = name;
                }
                _streets.Add(new Street { name = name, away = away, angle = math.atan2(away.y, away.x) });
            }
            _streets.Sort((a, b) => a.angle.CompareTo(b.angle));
            return differ;
        }

        private void CollectCorners(Entity node, float3 middle, List<Entity> replaced)
        {
            _corners.Clear();
            if (_em.HasBuffer<SubObject>(node))
            {
                var objects = _em.GetBuffer<SubObject>(node, isReadOnly: true);
                for (int i = 0; i < objects.Length; i++)
                {
                    Entity entity = objects[i].m_SubObject;
                    if (!_em.Exists(entity) || _em.HasComponent<Deleted>(entity) || !_em.HasComponent<Transform>(entity)) continue;
                    Carrier carrier = CarrierOf(entity);
                    if (carrier == Carrier.None) continue;
                    if (carrier == Carrier.Post) replaced.Add(entity);
                    float3 position = _em.GetComponentData<Transform>(entity).m_Position;
                    if (!TryGetCorner(math.normalizesafe(position.xz - middle.xz), out Corner corner)) continue;
                    corner.carrier = carrier;
                    corner.position = position;
                    Add(corner);
                }
            }
            for (int i = _corners.Count - 1; i >= 0; i--)
            {
                Corner corner = _corners[i];
                // On a light it stays where the light is.
                if (corner.carrier != Carrier.Post) continue;
                if (TryGetPavement(node, middle, corner.direction, out float3 place)) corner.position = place;
                else if (!HasRoom(node, corner.position))
                {
                    _corners.RemoveAt(i);
                    continue;
                }
                _corners[i] = corner;
            }
            if (_corners.Count > 0) return;
            for (int i = 0; i < _streets.Count; i++)
            {
                Corner corner = CornerAfter(i);
                if (!HasName(corner) || !TryGetPavement(node, middle, corner.direction, out corner.position)) continue;
                corner.carrier = Carrier.Post;
                _corners.Add(corner);
                return;
            }
        }

        /// <summary>One sign for each corner; one on a post of its own before one on a light.</summary>
        private void Add(in Corner corner)
        {
            for (int i = 0; i < _corners.Count; i++)
            {
                if (_corners[i].first != corner.first) continue;
                if (_corners[i].carrier == Carrier.Light && corner.carrier == Carrier.Post) _corners[i] = corner;
                return;
            }
            _corners.Add(corner);
        }

        /// <summary>The corner that lies in a direction from the junction. False when neither street
        /// beside it has a name.</summary>
        private bool TryGetCorner(float2 direction, out Corner corner)
        {
            float angle = math.atan2(direction.y, direction.x);
            int first = _streets.Count - 1;
            for (int i = 0; i < _streets.Count; i++)
                if (_streets[i].angle <= angle) first = i;
            corner = CornerAfter(first);
            return HasName(corner);
        }

        /// <summary>The corner between a street and the next one round the junction.</summary>
        private Corner CornerAfter(int first)
        {
            int second = (first + 1) % _streets.Count;
            float between = _streets[second].angle - _streets[first].angle;
            if (between <= 0f) between += 2f * math.PI;
            float angle = _streets[first].angle + between * 0.5f;
            return new Corner { first = first, second = second, direction = new float2(math.cos(angle), math.sin(angle)) };
        }

        private bool HasName(in Corner corner) => _streets[corner.first].name != null || _streets[corner.second].name != null;

        /// <summary>Whether the post is clear of every lane.</summary>
        private bool HasRoom(Entity node, float3 place) => _ground.IsOffLanes(node, place, kPostRoom, new Bounds1(place.y - kBelow, place.y + kPostTop));

        /// <summary>The middle of the pavement at a corner: of the ways on foot round the junction that
        /// do not cross a street, the one that lies in its direction. Where a lane runs over that, the next
        /// best.</summary>
        private bool TryGetPavement(Entity node, float3 middle, float2 direction, out float3 place)
        {
            place = default;
            if (!_em.HasBuffer<SubLane>(node)) return false;
            var lanes = _em.GetBuffer<SubLane>(node, isReadOnly: true);
            float limit = float.MaxValue;
            while (TryGetPavement(lanes, middle, direction, ref limit, out place))
                if (HasRoom(node, place)) return true;
            return false;
        }

        /// <param name="limit">Only what lies less well in the direction than this counts; gets how well
        /// the one that was found lies.</param>
        private bool TryGetPavement(DynamicBuffer<SubLane> lanes, float3 middle, float2 direction, ref float limit, out float3 place)
        {
            place = default;
            float best = kSameCorner;
            bool found = false;
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if (!_em.HasComponent<PedestrianLane>(lane) || !_em.HasComponent<Curve>(lane)
                    || (_em.GetComponentData<PedestrianLane>(lane).m_Flags & PedestrianLaneFlags.Crosswalk) != 0) continue;
                Bezier4x3 curve = _em.GetComponentData<Curve>(lane).m_Bezier;
                MathUtils.Distance(curve.xz, middle.xz, out float t);
                float3 point = MathUtils.Position(curve, t);
                float score = math.dot(math.normalizesafe(point.xz - middle.xz), direction);
                if (score <= best || score >= limit) continue;
                best = score;
                place = point;
                found = true;
            }
            limit = best;
            return found;
        }

        private Carrier CarrierOf(Entity entity)
        {
            Entity prefab = _em.GetComponentData<PrefabRef>(entity).m_Prefab;
            if (_carriers.TryGetValue(prefab, out Carrier carrier)) return carrier;
            bool isLight = _em.HasComponent<TrafficLightData>(prefab);
            if (isLight)
            {
                if (_prefabSystem.TryGetPrefab(prefab, out PrefabBase asset) && asset != null
                    && Array.Exists(s_Lights, name => asset.name.EndsWith(name, StringComparison.Ordinal))) carrier = Carrier.Light;
            }
            // Nothing else may be on it, because it is hidden.
            else if (_em.HasComponent<TrafficSignData>(prefab)
                     && _em.GetComponentData<TrafficSignData>(prefab).m_TypeMask == TrafficSignData.GetTypeMask(TrafficSignType.Street)) carrier = Carrier.Post;
            _carriers.Add(prefab, carrier);
            return carrier;
        }

        /// <summary>Keeps the best corner, with a post and two names if there is one, and next to it
        /// those that lie the farthest round.</summary>
        private void Choose(int most)
        {
            if (_corners.Count <= most) return;
            int best = 0;
            for (int i = 1; i < _corners.Count; i++)
                if (Rank(_corners[i]) > Rank(_corners[best])) best = i;
            Corner first = _corners[best];
            _corners.RemoveAt(best);
            _corners.Sort((a, b) => math.dot(a.direction, first.direction).CompareTo(math.dot(b.direction, first.direction)));
            _corners.RemoveRange(most - 1, _corners.Count - (most - 1));
            _corners.Insert(0, first);
        }

        private int Rank(in Corner corner)
        {
            string a = _streets[corner.first].name, b = _streets[corner.second].name;
            return (a != null && b != null && a != b ? 2 : 0) + (corner.carrier == Carrier.Post ? 1 : 0);
        }

        private void Place(Entity node, in Corner corner, List<RoadSign> result)
        {
            var sign = new RoadSign
            {
                id = new RoadSignId { node = node, kind = RoadSignKind.Street, heading = corner.direction },
                position = corner.position,
            };
            RoadSignUtils.Read(_em, sign.id, _edits);
            bool onLight = corner.carrier == Carrier.Light;
            float height = onLight ? _layout.Style.plateOnLight.x : kPlateHeight;
            float bottom = onLight ? _layout.Style.plateOnLight.y : kPlateBottom;
            if (!onLight) sign.AddBar(new float3(0f, -0.2f, 0f), new float3(0f, kPostTop, 0f), kPost);
            Street first = _streets[corner.first], second = _streets[corner.second];
            if (first.name != null) _layout.Plate(sign, sign.Label(_edits, 0, first.name), first.away, bottom, height);
            if (second.name != null && second.name != first.name) _layout.Plate(sign, sign.Label(_edits, 1, second.name), second.away, bottom, height);
            sign.ReadChanges(_edits);
            sign.Finish();
            result.Add(sign);
        }
    }
}
