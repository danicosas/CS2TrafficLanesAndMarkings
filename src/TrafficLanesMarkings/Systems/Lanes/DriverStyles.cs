using Game.Common;
using Game.Vehicles;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Who is a reckless driver and how fast each driver goes, by the city's settings
    /// (PolicyId.RecklessDrivers, PolicyId.DrivingStyles). The shares and ranges are those of
    /// Traffic Manager: President Edition (its RecklessDrivers levels, IsRecklessDriver and
    /// ApplyRealisticSpeeds). Nothing is stored: both follow from the random seed the game gives
    /// every vehicle and saves with it, so a driver is the same one for as long as the vehicle
    /// exists. Plain data, for jobs.
    /// </summary>
    internal struct DriverStyles
    {
        /// <summary>The fastest a driver who is not reckless goes, as a share of the limit.</summary>
        public const float kFastest = 1.3f;

        /// <summary>Set on Car.m_Flags together with CarFlags.Emergency while CarNavigationSystem
        /// looks at a reckless driver, to tell it from a vehicle on a call. A bit the game does not
        /// use (CarFlags ends at 0x1000); gone again before anything else runs.</summary>
        public const CarFlags kMark = (CarFlags)0x80000000u;

        // Picks the numbers drawn here out of the vehicle's seed; the game's own reasons are in
        // PseudoRandomSeed.
        private const uint kReason = 0x3C5Au;

        /// <summary>Every driver has a style of its own.</summary>
        public bool m_IsIndividual;

        /// <summary>Of all drivers, 0 to 1.</summary>
        public float m_RecklessShare;

        public static DriverStyles Of(CitySettings city) => new DriverStyles
        {
            m_IsIndividual = city.IsSet(PolicyId.DrivingStyles),
            m_RecklessShare = CityPolicies.RecklessShare(city.Get(PolicyId.RecklessDrivers)),
        };

        /// <summary>Everybody drives as the game has it.</summary>
        public readonly bool IsNeutral => !m_IsIndividual && m_RecklessShare <= 0f;

        public readonly bool IsReckless(PseudoRandomSeed seed)
        {
            Random random = seed.GetRandom(kReason);
            return IsReckless(ref random);
        }

        /// <summary>How fast the driver goes, as a share of the speed limit.</summary>
        public readonly float SpeedShare(PseudoRandomSeed seed, bool isTruck)
        {
            Random random = seed.GetRandom(kReason);
            bool isReckless = IsReckless(ref random);
            if (!m_IsIndividual) return isReckless ? 1.5f : 1f;
            float style = random.NextFloat();
            if (isTruck) return math.lerp(0.75f, 1f, style);
            return isReckless ? math.lerp(kFastest, 3f, style) : math.lerp(0.8f, kFastest, style);
        }

        private readonly bool IsReckless(ref Random random) => random.NextFloat() < m_RecklessShare;
    }
}
