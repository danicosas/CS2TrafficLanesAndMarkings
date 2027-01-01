using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>How a road end meets the junction in height; the first game's Node Controller has
    /// "flatten segment end" and "twist" for it. The numbers are saved and part of the UI contract
    /// (hooks/useJunctionShape.ts).</summary>
    public enum RoadEndLevel : byte
    {
        /// <summary>Not set: the height is the game's, which on the ground evens the slopes of the
        /// roads at a junction out.</summary>
        Game = 0,
        /// <summary>It is level, at the height of the junction.</summary>
        Flat = 1,
        /// <summary>A side road at a sloped junction: each of its edges meets the slope of the
        /// road beside it, so the end tilts with the junction.</summary>
        Meet = 2,
        /// <summary>It follows the road's own slope into the junction.</summary>
        Own = 3,
    }

    /// <summary>What the player set for one end of a road where it meets a junction. All zero:
    /// the end is as the game builds it. The units and limits are those of the first game's Node
    /// Controller (JunctionShapeUtils).</summary>
    public struct RoadEndValues
    {
        /// <summary>How far the road end sits back from the junction, in metres along the road
        /// from where the road without values begins. 0: as the game builds it.</summary>
        public float offset;
        /// <summary>The road end moved sideways, in metres; positive to the right as seen from
        /// the junction.</summary>
        public float shift;
        /// <summary>The end of the road turned on the spot, in degrees; positive to the left as
        /// seen from the junction.</summary>
        public float rotation;
        /// <summary>How far the game itself set the road end back when the player first set an
        /// offset. A smaller offset is no offset: the game never lets the end come closer than
        /// the crossing roads need. 0 without an offset.</summary>
        public float gameOffset;
        /// <summary>Degrees added to the slope that <see cref="level"/> gives the road end;
        /// positive: the road leaves the junction steeper upwards. Always 0 while the level is the
        /// game's.</summary>
        public float slope;
        public RoadEndLevel level;
        /// <summary>Percent added to the width of the road end; below zero it is narrower. Shown
        /// as in the first game: 100 plus this.</summary>
        public float stretch;
        /// <summary>The road end tilted about its own middle line, in degrees; positive: its right
        /// edge is up, as seen from the junction.</summary>
        public float twist;

        /// <summary>The height of the road end is the player's, not the game's.</summary>
        public bool HasSlope => level != RoadEndLevel.Game;
        /// <summary>The width or the tilt of the road end is the player's.</summary>
        public bool HasSection => stretch != 0f || twist != 0f;
        public bool IsDefault => offset == 0f && shift == 0f && rotation == 0f && !HasSlope && !HasSection;
    }

    /// <summary>
    /// Junction Shape: the values of the two ends of a road, on its edge, so they stay with the
    /// road whatever happens to the other roads at the junction. A road without values has no
    /// such component.
    ///
    /// The values take effect through the road's own <see cref="Game.Net.Curve"/>, which the
    /// game's geometry system builds the road and the junction from and which the game keeps,
    /// copies, cuts and joins by itself. <see cref="road"/> is that curve without the values,
    /// <see cref="applied"/> with them, as written last: a curve that differs from it was
    /// changed by the game since (<see cref="Geometry.RoadEndCurve.Follow"/>).
    ///
    /// A curve cannot carry all of a slope: the game evens the slopes of the roads at a junction
    /// out, and builds both edges of a road at one height. It cannot carry stretch and twist at
    /// all: the game takes the width from the road type. What is missing is put right after the
    /// game has built the junction (<see cref="Systems.Lanes.JunctionHeightSystem"/>).
    ///
    /// More values per end go at the end of the saved data, under a higher version number.
    /// </summary>
    public struct RoadEndShape : IComponentData, ISerializable
    {
        /// <summary>The end at Edge.m_Start, and the one at Edge.m_End.</summary>
        public RoadEndValues start;
        public RoadEndValues end;
        public Bezier4x3 road;
        public Bezier4x3 applied;

        public bool IsDefault => start.IsDefault && end.IsDefault;

        // 2: slope and level of both ends. 3: stretch and twist of both ends.
        private const int kVersion = 3;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(start.offset);
            writer.Write(start.shift);
            writer.Write(start.rotation);
            writer.Write(start.gameOffset);
            writer.Write(end.offset);
            writer.Write(end.shift);
            writer.Write(end.rotation);
            writer.Write(end.gameOffset);
            writer.Write(road);
            writer.Write(applied);
            writer.Write(start.slope);
            writer.Write((byte)start.level);
            writer.Write(end.slope);
            writer.Write((byte)end.level);
            writer.Write(start.stretch);
            writer.Write(start.twist);
            writer.Write(end.stretch);
            writer.Write(end.twist);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out start.offset);
            reader.Read(out start.shift);
            reader.Read(out start.rotation);
            reader.Read(out start.gameOffset);
            reader.Read(out end.offset);
            reader.Read(out end.shift);
            reader.Read(out end.rotation);
            reader.Read(out end.gameOffset);
            reader.Read(out road);
            reader.Read(out applied);
            if (version < 2) return;
            reader.Read(out start.slope);
            reader.Read(out byte level);
            start.level = (RoadEndLevel)level;
            reader.Read(out end.slope);
            reader.Read(out level);
            end.level = (RoadEndLevel)level;
            if (version < 3) return;
            reader.Read(out start.stretch);
            reader.Read(out start.twist);
            reader.Read(out end.stretch);
            reader.Read(out end.twist);
        }
    }
}
