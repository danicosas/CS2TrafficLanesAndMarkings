using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>A traffic light the game placed at a junction, with lamps for vehicles. The game's
    /// traffic light is a whole post, with a lamp set on it or on it and at the end of an arm, and
    /// shows one state.</summary>
    public struct SignalPost
    {
        public Entity entity;
        public Entity prefab;
        public Transform transform;
        /// <summary>Where it looks, on the ground.</summary>
        public float2 forward;
        /// <summary>A level crossing's barrier.</summary>
        public bool barrier;
    }

    /// <summary>
    /// Works out which of the program's lights each traffic light of a junction shows, and which
    /// ones are missing. Only the roads whose turns have different lights are touched, and roads
    /// that share a post with one of these.
    ///
    ///   - Every lane goes to the post the game gave it: the nearest one that faces its vehicles
    ///     (SecondaryObjectSystem.cs:2075-2120).
    ///   - The posts a road got that way are divided among its lights: each light gets the post whose
    ///     arm reaches its lanes best, by the reach and the sides the game chose the post for, and
    ///     then the one whose lamps are nearest to them. Posts left over repeat the light that suits
    ///     them best.
    ///   - A light left over gets a traffic light of its own on the post the game would show its
    ///     lanes at, of the kind the game would take for lanes at that distance
    ///     (<see cref="SignalHeadPrefabs"/>), above the ones that are there. The nearest lanes get
    ///     the lowest.
    ///   - A barrier is for the whole road: it stays that, and every light of the road is added on
    ///     its post.
    ///
    /// Filled by <see cref="SignalHeadSystem"/>. Main thread.
    /// </summary>
    public sealed class SignalHeadPlan
    {
        /// <summary>What a post shows.</summary>
        public struct Head
        {
            /// <summary>Index of the road, or -1 for every lane the game gave the post.</summary>
            public int road;
            public VehicleMovements ways;
            /// <summary>The ways have different lights (SignalHead.mixed).</summary>
            public bool mixed;
            /// <summary>The steps in which it is green, as bits, when they do not.</summary>
            public int green;
        }

        /// <summary>A traffic light to add.</summary>
        public struct Addition
        {
            public int light;
            public int post;
            public Entity prefab;
            /// <summary>How many head heights above the foot of the post.</summary>
            public int level;
        }

        // Costs more than any distance: the game would not have let the post serve these lanes.
        private const float kOutOfReach = 100f;
        // Between posts that reach the lanes equally well the nearer lamps count, per metre.
        private const float kNearness = 0.1f;

        // Given.
        public readonly List<SignalPost> posts = new List<SignalPost>();
        public readonly List<TurnLight> lights = new List<TurnLight>();
        public readonly List<SignalLane> lanes = new List<SignalLane>();

        // Worked out: per lane the post the game shows it at, or -1; per post what it shows.
        public readonly List<int> postOf = new List<int>();
        public readonly List<Head> heads = new List<Head>();
        public readonly List<Addition> additions = new List<Addition>();
        /// <summary>A light found no traffic light to add, and shares one, or has no post that
        /// faces its lanes, and shows on none.</summary>
        public bool Incomplete { get; private set; }

        private SignalHeadPrefabs _prefabs;
        // Per post, the roads it serves, as bits, and how many heads are on it by now.
        private readonly List<int> _roadsOf = new List<int>();
        private readonly List<int> _levels = new List<int>();
        private readonly List<float> _distances = new List<float>();
        // Lights of the roads that are divided: all, and those without a traffic light yet.
        private readonly List<int> _all = new List<int>();
        private readonly List<int> _waiting = new List<int>();

        /// <param name="roads">The roads, as bits, whose turns have different lights.</param>
        public void Make(int roads, bool leftHandTraffic, SignalHeadPrefabs prefabs)
        {
            _prefabs = prefabs;
            Incomplete = false;
            additions.Clear();
            heads.Clear();
            _roadsOf.Clear();
            _levels.Clear();
            for (int p = 0; p < posts.Count; p++)
            {
                heads.Add(new Head { road = -1 });
                _roadsOf.Add(0);
                _levels.Add(0);
            }
            GiveLanes(leftHandTraffic);
            if (roads == 0) return;
            roads = WithSharedPosts(roads);

            _all.Clear();
            for (int l = 0; l < lights.Count; l++)
            {
                if ((roads & (1 << lights[l].approach)) == 0) continue;
                if (PostOfLight(l) >= 0) _all.Add(l);
                else Incomplete = true;
            }
            _waiting.Clear();
            _waiting.AddRange(_all);
            for (int p = 0; p < posts.Count; p++)
            {
                if (posts[p].barrier && (_roadsOf[p] & roads) != 0) ShowWholeRoad(p);
            }
            Divide();
            Add();
        }

        private void GiveLanes(bool leftHandTraffic)
        {
            postOf.Clear();
            _distances.Clear();
            for (int i = 0; i < lanes.Count; i++)
            {
                float distance = 0f;
                int post = lanes[i].roadLane ? Nearest(lanes[i], leftHandTraffic, false, out distance) : -1;
                postOf.Add(post);
                _distances.Add(distance);
                if (post >= 0) _roadsOf[post] |= 1 << lanes[i].approach;
            }
            // The game shows no light for a track of its own: one with a light goes with the lanes
            // of its road.
            for (int i = 0; i < lanes.Count; i++)
            {
                if (lanes[i].roadLane) continue;
                postOf[i] = Nearest(lanes[i], leftHandTraffic, true, out float distance);
                _distances[i] = distance;
            }
        }

        private int Nearest(in SignalLane lane, bool leftHandTraffic, bool ofItsRoad, out float distance)
        {
            float3 from = SignalGeometry.LightSide(lane.curve, leftHandTraffic, out float2 direction);
            int best = -1;
            distance = float.MaxValue;
            for (int p = 0; p < posts.Count; p++)
            {
                if (ofItsRoad && (_roadsOf[p] & (1 << lane.approach)) == 0) continue;
                if (!SignalGeometry.FacesTraffic(posts[p].forward, direction)) continue;
                float away = math.distance(from, posts[p].transform.m_Position);
                if (away >= distance) continue;
                distance = away;
                best = p;
            }
            return best;
        }

        // A post that shows a turn of one road no longer shows the lanes of another.
        private int WithSharedPosts(int roads)
        {
            bool more;
            do
            {
                more = false;
                for (int p = 0; p < posts.Count; p++)
                {
                    if ((_roadsOf[p] & roads) == 0 || (_roadsOf[p] & ~roads) == 0) continue;
                    roads |= _roadsOf[p];
                    more = true;
                }
            }
            while (more);
            return roads;
        }

        /// <summary>The post at which the game shows the light's nearest lane, or -1.</summary>
        private int PostOfLight(int light)
        {
            int post = -1;
            float best = float.MaxValue;
            for (int i = 0; i < lanes.Count; i++)
            {
                if (postOf[i] < 0 || _distances[i] >= best || !lights[light].IsFor(lanes[i])) continue;
                best = _distances[i];
                post = postOf[i];
            }
            return post;
        }

        private void ShowWholeRoad(int post)
        {
            var head = new Head { road = math.tzcnt(_roadsOf[post]) };
            int count = 0;
            for (int l = 0; l < lights.Count; l++)
            {
                if (lights[l].approach != head.road) continue;
                head.ways.Add(lights[l].ways);
                head.green = lights[l].green;
                count++;
            }
            head.mixed = count > 1;
            heads[post] = head;
        }

        private void Divide()
        {
            while (TakeCheapest(_waiting, out int post, out int index))
            {
                Show(post, _waiting[index]);
                _waiting.RemoveAt(index);
            }
            // Posts left over.
            while (TakeCheapest(_all, out int post, out int index)) Show(post, _all[index]);
        }

        private void Show(int post, int light) => heads[post] = HeadFor(light);

        /// <summary>A traffic light that shows this light and no other.</summary>
        public Head HeadFor(int light)
            => new Head { road = lights[light].approach, ways = lights[light].ways, green = lights[light].green };

        /// <summary>The post without a light yet and the light of a road it serves that go together
        /// best. False when no post is left.</summary>
        private bool TakeCheapest(List<int> candidates, out int post, out int index)
        {
            post = index = -1;
            float best = float.MaxValue;
            for (int p = 0; p < posts.Count; p++)
            {
                if (heads[p].road >= 0 || posts[p].barrier) continue;
                for (int c = 0; c < candidates.Count; c++)
                {
                    int light = candidates[c];
                    if ((_roadsOf[p] & (1 << lights[light].approach)) == 0) continue;
                    float cost = Cost(light, p);
                    if (cost >= best) continue;
                    best = cost;
                    post = p;
                    index = c;
                }
            }
            return post >= 0;
        }

        private float Cost(int light, int post)
        {
            Measure(light, post, out float left, out float right, out float lamps);
            float cost = _prefabs.Reaches(posts[post].prefab, left, right, out float miss) ? miss : miss + kOutOfReach;
            return cost + lamps * kNearness;
        }

        /// <summary>How far the light's lanes reach to the two sides of the post, as the game
        /// measures it (SecondaryObjectSystem.cs:2193-2201), and how far the nearest of them is from
        /// below the end of its arm.</summary>
        private void Measure(int light, int post, out float left, out float right, out float lamps)
        {
            left = right = 0f;
            lamps = float.MaxValue;
            float arm = _prefabs.ArmEnd(posts[post].prefab);
            for (int i = 0; i < lanes.Count; i++)
            {
                if (!lights[light].IsFor(lanes[i])) continue;
                float2 direction = math.normalizesafe(MathUtils.StartTangent(lanes[i].curve).xz);
                float side = math.dot(MathUtils.Right(direction), posts[post].transform.m_Position.xz - lanes[i].curve.a.xz);
                if (side > 0f) right = math.max(right, side);
                else left = math.max(left, -side);
                lamps = math.min(lamps, math.abs(side - arm));
            }
        }

        private void Add()
        {
            _waiting.Sort((a, b) => Farthest(a).CompareTo(Farthest(b)));
            for (int i = 0; i < _waiting.Count; i++)
            {
                int light = _waiting[i];
                int post = PostOfLight(light);
                Measure(light, post, out float left, out float right, out _);
                Entity prefab = _prefabs.Choose(posts[post].prefab, left, right);
                if (prefab == Entity.Null)
                {
                    Incomplete = true;
                    ShareHead(light);
                    continue;
                }
                additions.Add(new Addition { light = light, post = post, prefab = prefab, level = ++_levels[post] });
            }
        }

        private float Farthest(int light)
        {
            Measure(light, PostOfLight(light), out float left, out float right, out _);
            return math.max(left, right);
        }

        // Without a traffic light to add, the road's lights show together, as the game does it.
        private void ShareHead(int light)
        {
            int best = -1;
            float bestCost = float.MaxValue;
            for (int p = 0; p < posts.Count; p++)
            {
                if (posts[p].barrier || heads[p].road != lights[light].approach) continue;
                float cost = Cost(light, p);
                if (cost >= bestCost) continue;
                bestCost = cost;
                best = p;
            }
            if (best < 0) return;
            var head = heads[best];
            head.ways.Add(lights[light].ways);
            head.mixed = true;
            heads[best] = head;
        }
    }
}
