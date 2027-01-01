using UnityEngine;

namespace TrafficLanesMarkings.Systems.Signs
{
    /// <summary>A distance at which an exit is announced, and how the sign says it.</summary>
    internal readonly struct SignDistance
    {
        public readonly float metres;
        public readonly string text;

        public SignDistance(float metres, string text)
        {
            this.metres = metres;
            this.text = text;
        }
    }

    /// <summary>
    /// How signs look and speak in one part of the world. American: the green guide signs of the
    /// Manual on Uniform Traffic Control Devices, with arrows that point down at the lanes that go
    /// straight on, the number of the exit on a tab of its own and "EXIT ONLY" on yellow where a lane
    /// ends in the exit. European: the blue signs of the motorways, with arrows that point up, and the
    /// German word for an exit, as in the mod Smart Road Signs, whose colours both have.
    /// </summary>
    internal sealed class SignStyle
    {
        public static readonly Color32 White = new Color32(242, 250, 242, 255);
        public static readonly Color32 Black = new Color32(10, 13, 13, 255);
        public static readonly Color32 Yellow = new Color32(255, 184, 26, 255);
        public static readonly Color32 ShieldBlue = new Color32(5, 46, 122, 255);
        public static readonly Color32 ShieldRed = new Color32(168, 20, 18, 255);

        public static readonly SignStyle American = new SignStyle
        {
            isAmerican = true,
            guide = new Color32(5, 87, 41, 255),
            plate = new Color32(3, 92, 51, 255),
            exitWord = "EXIT",
            routePrefix = "",
            laneArrow = 180f,
            distances = new[] { new SignDistance(1609f, "1 MILE"), new SignDistance(805f, "1/2 MILE"), new SignDistance(402f, "1/4 MILE") },
            plateOnLight = new Vector2(0.35f, 4.4f),
        };

        public static readonly SignStyle European = new SignStyle
        {
            guide = new Color32(0, 41, 133, 255),
            plate = new Color32(5, 46, 122, 255),
            exitWord = "Ausfahrt",
            routePrefix = "A ",
            laneArrow = 0f,
            distances = new[] { new SignDistance(1000f, "1000 m"), new SignDistance(500f, "500 m"), new SignDistance(300f, "300 m") },
            plateOnLight = new Vector2(0.2f, 3.5f),
        };

        public bool isAmerican;
        /// <summary>The boards on highways, and the plates with street names.</summary>
        public Color32 guide;
        public Color32 plate;
        public string exitWord;
        /// <summary>Before the number of a highway.</summary>
        public string routePrefix;
        /// <summary>Which way the arrow of a lane that goes straight on points, in degrees clockwise
        /// from up.</summary>
        public float laneArrow;
        /// <summary>The farthest first.</summary>
        public SignDistance[] distances;
        /// <summary>The height of a street name's plate on a traffic light, and how high up it is:
        /// those of the mod Maestro Dynamic Street Sign.</summary>
        public Vector2 plateOnLight;
    }
}
