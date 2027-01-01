using TrafficLanesMarkings.Components;
using EdgeStyle = TrafficLanesMarkings.TLMSetting.EdgeLineStyleEnum;
using ParkingStyle = TrafficLanesMarkings.TLMSetting.ParkingLineStyleEnum;
using ParkingEndStyle = TrafficLanesMarkings.TLMSetting.ParkingEndStyleEnum;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>The options for the automatic lines as they count now: an option that needs
    /// another one is off with it.</summary>
    internal readonly struct AutoLineOptions
    {
        public readonly bool edge;
        public readonly EdgeStyle edgeStyle;
        public readonly bool yellowLeft;
        public readonly bool parking;
        public readonly ParkingStyle parkingStyle;
        public readonly bool parkingEnds;
        public readonly ParkingEndStyle parkingEndStyle;

        private AutoLineOptions(TLMSetting settings)
        {
            edge = settings.EdgeLineEnabled;
            edgeStyle = settings.EdgeLineStyle;
            yellowLeft = edge && settings.YellowLeftLineEnabled;
            parking = settings.ParkingMarkingsEnabled;
            parkingStyle = settings.ParkingLineStyle;
            parkingEndStyle = settings.ParkingEndStyle;
            parkingEnds = parking && parkingEndStyle != ParkingEndStyle.None;
        }

        // While the game closes, Mod.Settings is gone before the last frame.
        private static AutoLineOptions s_Current;

        /// <summary>Main thread only.</summary>
        public static AutoLineOptions Current
        {
            get
            {
                if (Mod.Settings != null) s_Current = new AutoLineOptions(Mod.Settings);
                return s_Current;
            }
        }

        /// <summary>Which of the lines are on, as one number.</summary>
        public int Switches => (edge ? 1 : 0) | (yellowLeft ? 2 : 0) | (parking ? 4 : 0) | (parkingEnds ? 8 : 0);

        /// <summary>What a city is painted with under these options. Only cities with the North
        /// American theme have yellow left lines.</summary>
        public AutoLinePaint PaintOf(bool isNA) => new AutoLinePaint
        {
            edge = edge ? (int)edgeStyle + 1 : 0,
            yellowLeft = yellowLeft && isNA ? 1 : 0,
            parking = parking ? ((int)parkingStyle << 8) + (int)parkingEndStyle + 1 : 0,
        };
    }
}
