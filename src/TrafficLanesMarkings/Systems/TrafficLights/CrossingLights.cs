using Unity.Collections;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>
    /// Works out the crossings of one junction that follow the vehicle lights
    /// (SignalMovements.PedestrianAuto), for TrafficLightProgramSystem in its job and for the
    /// tools and the panel on the main thread. First every way vehicles take through the
    /// junction is added, then for a timed program every step, then lights can be resolved.
    /// The lights are the stored ones of a step, one entry per road.
    ///
    /// Such a crossing is red while a way that drives over it is green
    /// (<see cref="SignalGeometry.Crossed"/>), for cars, buses or trams, each by the light they
    /// go by. One that would be green in no step of a timed
    /// program is green in every step where it follows them, as in Traffic Manager: President
    /// Edition (TimedTrafficLights.CheckInvalidPedestrianLights): pedestrians would never get
    /// over the road otherwise.
    /// </summary>
    public struct CrossingLights
    {
        // Left, Ahead, Right and UTurn: the lowest bits of SignalMovements.
        private const int kWays = 4;
        // Cars, Buses and Trams: the lowest bits of SignalVehicles.
        private const int kKinds = 3;
        private const int kMaxRoads = 31;

        // Per road, kind of vehicle and way, the roads whose crossings it drives over, as bits.
        private FixedList4096Bytes<int> _crossed;
        // The roads whose crossing is green in at least one added step, as bits.
        private int _green;
        private bool _hasSteps;

        public CrossingLights(int roads)
        {
            _crossed = default;
            _green = 0;
            _hasSteps = false;
            int count = math.min(roads, kMaxRoads) * kKinds * kWays;
            for (int i = 0; i < count; i++) _crossed.Add(0);
        }

        /// <summary>Adds one way these kinds of vehicles take from <paramref name="road"/> to
        /// the roads <paramref name="targets"/> (bits).</summary>
        public void AddWay(int road, SignalVehicles vehicles, SignalMovements movement, int targets, bool leftHandTraffic)
        {
            for (int kind = 0; kind < kKinds; kind++)
            {
                if (((int)vehicles & (1 << kind)) == 0) continue;
                int i = (road * kKinds + kind) * kWays + math.tzcnt((int)movement);
                if (i < _crossed.Length) _crossed[i] |= SignalGeometry.Crossed(movement, road, targets, leftHandTraffic);
            }
        }

        /// <summary>Adds one step of a timed program, its lights as stored.</summary>
        public void AddStep(FixedList128Bytes<RoadLights> stored)
        {
            int crossed = CrossedBy(stored);
            for (int a = 0; a < stored.Length; a++)
            {
                if ((SignalGeometry.Resolve(stored[a].green.cars, (crossed & (1 << a)) != 0) & SignalMovements.Pedestrian) != 0)
                    _green |= 1 << a;
            }
            _hasSteps = true;
        }

        /// <summary>Changes a step's lights from what is stored to what they show.</summary>
        public void Resolve(ref FixedList128Bytes<RoadLights> lights)
        {
            int crossed = CrossedBy(lights);
            if (_hasSteps) crossed &= _green;
            for (int a = 0; a < lights.Length; a++)
            {
                var road = lights[a];
                road.green.cars = SignalGeometry.Resolve(road.green.cars, (crossed & (1 << a)) != 0);
                lights[a] = road;
            }
        }

        private int CrossedBy(FixedList128Bytes<RoadLights> stored)
        {
            int crossed = 0;
            for (int i = 0; i < _crossed.Length; i++)
            {
                if (_crossed[i] == 0) continue;
                int kind = i / kWays % kKinds;
                var green = stored[i / (kWays * kKinds)].GreenFor((SignalVehicles)(1 << kind));
                if (((int)green & (1 << (i % kWays))) != 0) crossed |= _crossed[i];
            }
            return crossed;
        }
    }
}
