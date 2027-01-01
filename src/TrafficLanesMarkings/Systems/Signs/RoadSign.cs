using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Signs
{
    internal enum SignShapeKind : byte
    {
        /// <summary>A filled rectangle, with round corners if <see cref="SignShape.radius"/> is
        /// set.</summary>
        Box,
        /// <summary>An arrow as high and as wide as twice <see cref="SignShape.half"/>, turned by
        /// <see cref="SignShape.angle"/>.</summary>
        Arrow,
    }

    /// <summary>A coloured shape on a board. Metres from the board's lower left corner, as it is
    /// read. Plain data: SignPainter hands these to a job.</summary>
    internal struct SignShape
    {
        public SignShapeKind kind;
        public float2 centre;
        public float2 half;
        public float radius;
        /// <summary>For an arrow, in radians clockwise from pointing up.</summary>
        public float angle;
        public Color32 color;
    }

    /// <summary>A line of text on a board: where it begins on its baseline, and the height of its
    /// capital letters, in metres.</summary>
    internal struct SignText
    {
        public string text;
        public float2 at;
        public float capHeight;
        public Color32 color;
    }

    /// <summary>One board of a sign. Its place is in the sign's own axes.</summary>
    internal sealed class SignBoard
    {
        /// <summary>The lower left corner of the front, as it is read.</summary>
        public float3 corner;
        /// <summary>The way the text runs.</summary>
        public float3 right;
        public float2 size;
        public float thickness;
        /// <summary>The same on the back.</summary>
        public bool twoSided;
        public readonly List<SignShape> shapes = new List<SignShape>();
        public readonly List<SignText> texts = new List<SignText>();

        /// <summary>The way the front faces.</summary>
        public float3 Front => math.cross(new float3(0f, 1f, 0f), right);
    }

    /// <summary>A square steel bar of a post or a beam, in the sign's own axes.</summary>
    internal struct SignBar
    {
        public float3 from;
        public float3 to;
        public float thickness;
    }

    /// <summary>A name on a sign that the player can change.</summary>
    internal struct SignLabel
    {
        public byte part;
        /// <summary>The name TLM found.</summary>
        public string automatic;
        /// <summary>What the sign says.</summary>
        public string shown;
    }

    /// <summary>
    /// One sign as it was worked out: where it stands, its boards and its steel. In its own axes z
    /// points to the driver who reads it and y up, so x points to that driver's left
    /// (<see cref="At"/>).
    /// </summary>
    internal sealed class RoadSign
    {
        public RoadSignId id;
        public float3 position;
        public quaternion rotation = quaternion.identity;
        public readonly List<SignBoard> boards = new List<SignBoard>();
        public readonly List<SignBar> bars = new List<SignBar>();
        public readonly List<SignLabel> labels = new List<SignLabel>();
        /// <summary>By the player.</summary>
        public bool hidden;
        public bool edited;
        public bool castsShadow;

        // Set by Finish.

        /// <summary>In the world.</summary>
        public Bounds bounds;
        public float size;
        /// <summary>The same for two signs that look the same and stand the same.</summary>
        public ulong hash;
        /// <summary>The same for two signs with the same boards.</summary>
        public ulong faceHash;

        // For RoadSignRenderSystem.
        public Mesh mesh;
        public bool near;
        public float distanceSq;

        /// <summary>A point in the sign's axes: metres to the right and up as the driver sees it, and
        /// towards the driver.</summary>
        public static float3 At(float right, float up, float towards) => new float3(-right, up, towards);

        /// <summary>Raises the boards of a sign on posts of its own; the posts grow with them.</summary>
        public void Lift(float metres)
        {
            for (int i = 0; i < boards.Count; i++) boards[i].corner.y += metres;
            for (int i = 0; i < bars.Count; i++)
            {
                SignBar bar = bars[i];
                bar.to.y += metres;
                bars[i] = bar;
            }
        }

        public void AddBar(float3 from, float3 to, float thickness) => bars.Add(new SignBar { from = from, to = to, thickness = thickness });

        /// <summary>Lists a name, and returns what the sign says there: the name, or what the player
        /// wrote in its place.</summary>
        public string Label(List<RoadSignEdit> edits, byte part, string automatic)
        {
            string shown = automatic;
            for (int i = 0; i < edits.Count; i++)
                if (edits[i].part == part) shown = edits[i].text.ToString();
            labels.Add(new SignLabel { part = part, automatic = automatic, shown = shown });
            return shown;
        }

        public void ReadChanges(List<RoadSignEdit> edits)
        {
            edited = edits.Count > 0;
            hidden = edits.Exists(edit => edit.part == RoadSignEdit.kHide);
        }

        public void DropMesh()
        {
            if (mesh == null) return;
            Object.Destroy(mesh);
            mesh = null;
        }

        /// <summary>Called once, when everything above is in place.</summary>
        public void Finish()
        {
            var face = Fnv1a.Create();
            float3 min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < boards.Count; i++)
            {
                SignBoard board = boards[i];
                Include(board.corner, ref min, ref max);
                Include(board.corner + board.right * board.size.x + new float3(0f, board.size.y, 0f), ref min, ref max);
                Hash(ref face, board);
            }
            faceHash = face.Value;
            var whole = face;
            whole.Add(hidden);
            whole.Add(edited);
            Add(ref whole, position);
            Add(ref whole, rotation.value.xyz);
            for (int i = 0; i < boards.Count; i++)
            {
                Add(ref whole, boards[i].corner);
                Add(ref whole, boards[i].right);
            }
            for (int i = 0; i < bars.Count; i++)
            {
                Include(bars[i].from, ref min, ref max);
                Include(bars[i].to, ref min, ref max);
                Add(ref whole, bars[i].from);
                Add(ref whole, bars[i].to);
            }
            for (int i = 0; i < labels.Count; i++) whole.Add(labels[i].automatic.GetHashCode());
            hash = whole.Value;
            size = math.cmax(max - min);
            // Whichever way it is turned.
            float3 middle = position + math.rotate(rotation, (min + max) * 0.5f);
            bounds = new Bounds(middle, Vector3.one * (math.length(max - min) + 0.5f));
        }

        private static void Include(float3 point, ref float3 min, ref float3 max)
        {
            min = math.min(min, point);
            max = math.max(max, point);
        }

        private static void Add(ref Fnv1a hash, float3 value)
        {
            hash.Add(value.x);
            hash.Add(value.y);
            hash.Add(value.z);
        }

        private static void Add(ref Fnv1a hash, Color32 color) => hash.Add(color.r | (color.g << 8) | (color.b << 16));

        private static void Hash(ref Fnv1a hash, SignBoard board)
        {
            hash.Add(board.size.x);
            hash.Add(board.size.y);
            for (int i = 0; i < board.shapes.Count; i++)
            {
                SignShape shape = board.shapes[i];
                hash.Add((int)shape.kind);
                Add(ref hash, new float3(shape.centre, shape.radius));
                Add(ref hash, new float3(shape.half, shape.angle));
                Add(ref hash, shape.color);
            }
            for (int i = 0; i < board.texts.Count; i++)
            {
                SignText text = board.texts[i];
                hash.Add(text.text.GetHashCode());
                Add(ref hash, new float3(text.at, text.capHeight));
                Add(ref hash, text.color);
            }
        }
    }
}
