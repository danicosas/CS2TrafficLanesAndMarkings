using System.Collections.Generic;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>A lamp for vehicles on a traffic light.</summary>
    public struct SignalLens
    {
        /// <summary>In the traffic light's own space, a little in front of the middle of the lamp:
        /// the foot of the post is at 0, y is up and z points to the drivers.</summary>
        public float3 centre;
        public float radius;
    }

    /// <summary>
    /// Where the lamps for vehicles are on the game's own traffic lights, by the name of their
    /// prefab. The game knows each lamp's colour and purpose (ProceduralLight) but not its place.
    ///
    /// Measured in the game's meshes (Blob.cok, game 1.7), whose vertex colours say which lamp a
    /// triangle belongs to. The European lamps are domes; the American ones are painted on a flat
    /// plate, and their visors say where. The offsets the add-on baipinDTL found by eye lie within
    /// 2 cm of these. Every light has red, amber and green above each other, once on the post and,
    /// with a mast arm, larger at its end; both sets show the same (TrafficLight.m_GroupMask0).
    ///
    /// Not here, so without arrows: lights for pedestrians only, the barriers of level crossings and
    /// bridges, whose lamps are for the whole road, and the lights of asset packs.
    /// </summary>
    public static class SignalLenses
    {
        private struct Model
        {
            public string[] prefabs;
            public Row[] rows;
        }

        /// <summary>Three lamps above each other.</summary>
        private struct Row
        {
            public float3 middle;
            public float spacing;
            public float radius;

            public Row(float x, float y, float z, float spacing, float radius)
            {
                middle = new float3(x, y, z);
                this.spacing = spacing;
                this.radius = radius;
            }
        }

        // Metres in front of the lamp, so the two do not flicker through each other.
        private const float kGap = 0.005f;

        // The radius is a little more than the lamp's, up to the visor around it.
        private static readonly Model[] kModels =
        {
            // European, on the post.
            new Model
            {
                prefabs = new[] { "EU_TrafficLightCar01", "EU_TrafficLightCarCrosswalk01", "EU_TrafficLightCarCrosswalkLeft01", "EU_TrafficLightCarCrosswalkRight01" },
                rows = new[] { new Row(0f, 2.925f, 0.3106f, 0.3314f, 0.131f) },
            },
            // European, with an arm to one side.
            new Model
            {
                prefabs = new[] { "EU_TrafficLightCarLeft01" },
                rows = new[] { new Row(0f, 2.9242f, 0.3203f, 0.3314f, 0.131f), new Row(-3.4788f, 6.531f, 0.3597f, 0.3977f, 0.157f) },
            },
            new Model
            {
                prefabs = new[] { "EU_TrafficLightCarRight01" },
                rows = new[] { new Row(0f, 2.9242f, 0.3203f, 0.3314f, 0.131f), new Row(3.4788f, 6.531f, 0.3597f, 0.3977f, 0.157f) },
            },
            // The same with lights for pedestrians, which have an arm of their own.
            new Model
            {
                prefabs = new[] { "EU_TrafficLightCarLeftCrosswalk01", "EU_TrafficLightCarCrosswalkLeft02" },
                rows = new[] { new Row(0f, 2.9243f, 0.3202f, 0.3314f, 0.131f), new Row(-3.4744f, 6.5323f, 0.3679f, 0.3977f, 0.157f) },
            },
            new Model
            {
                prefabs = new[] { "EU_TrafficLightCarRightCrosswalk01", "EU_TrafficLightCarCrosswalkRight02" },
                rows = new[] { new Row(0f, 2.9243f, 0.3202f, 0.3314f, 0.131f), new Row(3.4744f, 6.5323f, 0.3679f, 0.3977f, 0.157f) },
            },
            // North American, on the post.
            new Model
            {
                prefabs = new[] { "NA_TrafficLightCar01", "NA_TrafficLightCarCrosswalk01", "NA_TrafficLightCarCrosswalkLeft01", "NA_TrafficLightCarCrosswalkRight01" },
                rows = new[] { new Row(0f, 2.9348f, 0.1323f, 0.3893f, 0.154f) },
            },
            // North American, with an arm to one side.
            new Model
            {
                prefabs = new[] { "NA_TrafficLightCarLeft01", "NA_TrafficLightCarLeftCrosswalk01", "NA_TrafficLightCarCrosswalkLeft02" },
                rows = new[] { new Row(0f, 2.9348f, 0.3546f, 0.3893f, 0.154f), new Row(-2.9031f, 6.2319f, 0.2002f, 0.467f, 0.185f) },
            },
            new Model
            {
                prefabs = new[] { "NA_TrafficLightCarRight01", "NA_TrafficLightCarRightCrosswalk01", "NA_TrafficLightCarCrosswalkRight02" },
                rows = new[] { new Row(0f, 2.9348f, 0.3546f, 0.3893f, 0.154f), new Row(2.9031f, 6.2319f, 0.2002f, 0.467f, 0.185f) },
            },
        };

        // After kModels: static fields are set in the order they stand in.
        private static readonly Dictionary<string, (byte first, byte count)> s_lensesOf = new Dictionary<string, (byte first, byte count)>();

        /// <summary>The lamps of all these traffic lights, those of one kind next to each
        /// other.</summary>
        public static readonly SignalLens[] All = MakeAll();

        /// <summary>Which of <see cref="All"/> are on the traffic light with this prefab name.
        /// False when it is not known where its lamps are.</summary>
        public static bool TryGet(string prefabName, out byte first, out byte count)
        {
            bool known = s_lensesOf.TryGetValue(prefabName, out var lenses);
            first = lenses.first;
            count = lenses.count;
            return known;
        }

        private static SignalLens[] MakeAll()
        {
            var all = new List<SignalLens>();
            foreach (var model in kModels)
            {
                int first = all.Count;
                foreach (var row in model.rows)
                {
                    for (int step = -1; step <= 1; step++)
                        all.Add(new SignalLens { centre = row.middle + new float3(0f, step * row.spacing, kGap), radius = row.radius });
                }
                foreach (string prefab in model.prefabs) s_lensesOf[prefab] = ((byte)first, (byte)(all.Count - first));
            }
            return all.ToArray();
        }
    }
}
