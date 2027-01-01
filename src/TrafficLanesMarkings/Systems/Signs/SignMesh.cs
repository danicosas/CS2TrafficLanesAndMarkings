using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace TrafficLanesMarkings.Systems.Signs
{
    /// <summary>
    /// Builds the mesh of a sign, in its own axes: part 0 is the steel, with the posts, the beams and
    /// the backs and edges of the boards, part 1 the painted fronts. Main thread only.
    /// </summary>
    internal static class SignMesh
    {
        public const int kSteel = 0;
        public const int kFace = 1;

        // The paint lies this far in front of the board, in metres, so that the two do not flicker.
        private const float kPaint = 0.006f;

        private static readonly List<Vector3> s_Vertices = new List<Vector3>();
        private static readonly List<Vector3> s_Normals = new List<Vector3>();
        private static readonly List<Vector2> s_Uvs = new List<Vector2>();
        private static readonly List<int>[] s_Triangles = { new List<int>(), new List<int>() };

        public static Mesh Build(RoadSign sign)
        {
            s_Vertices.Clear();
            s_Normals.Clear();
            s_Uvs.Clear();
            s_Triangles[kSteel].Clear();
            s_Triangles[kFace].Clear();

            for (int i = 0; i < sign.bars.Count; i++) AddBar(sign.bars[i]);
            var sheet = new SignSheet(sign.boards);
            var up = new float3(0f, 1f, 0f);
            for (int i = 0; i < sign.boards.Count; i++)
            {
                SignBoard board = sign.boards[i];
                float3 front = board.Front;
                float3 half = new float3(board.size * 0.5f, board.thickness * 0.5f);
                float3 middle = board.corner + board.right * half.x + up * half.y - front * half.z;
                AddBox(middle, board.right, up, front, half);
                float4 uv = sheet.UvOf(i);
                AddFace(middle, board.right, up, front, half, uv);
                if (board.twoSided) AddFace(middle, -board.right, up, -front, half, uv);
            }

            var mesh = new Mesh { name = "TrafficLanesMarkings Sign", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(s_Vertices);
            mesh.SetNormals(s_Normals);
            mesh.SetUVs(0, s_Uvs);
            mesh.subMeshCount = s_Triangles.Length;
            mesh.SetTriangles(s_Triangles[kSteel], kSteel);
            mesh.SetTriangles(s_Triangles[kFace], kFace);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddBar(in SignBar bar)
        {
            float3 along = math.normalizesafe(bar.to - bar.from, new float3(0f, 1f, 0f));
            float3 side = math.normalizesafe(math.cross(along, new float3(0f, 0f, 1f)), new float3(1f, 0f, 0f));
            float3 depth = math.cross(along, side);
            float half = bar.thickness * 0.5f;
            AddBox((bar.from + bar.to) * 0.5f, along, side, depth, new float3(math.distance(bar.from, bar.to) * 0.5f, half, half));
        }

        /// <summary>A box around <paramref name="middle"/> along three axes.</summary>
        private static void AddBox(float3 middle, float3 x, float3 y, float3 z, float3 half)
        {
            AddSide(middle, x, y, z, half);
            AddSide(middle, -x, y, z, half);
            AddSide(middle, y, x, z, half.yxz);
            AddSide(middle, -y, x, z, half.yxz);
            AddSide(middle, z, x, y, half.zxy);
            AddSide(middle, -z, x, y, half.zxy);
        }

        /// <summary>The side of a box that faces <paramref name="outward"/>; the sizes are in the order
        /// of the three axes.</summary>
        private static void AddSide(float3 middle, float3 outward, float3 a, float3 b, float3 half)
        {
            float3 centre = middle + outward * half.x;
            a *= half.y;
            b *= half.z;
            AddQuad(kSteel, centre - a - b, centre - a + b, centre + a + b, centre + a - b, outward, default);
        }

        /// <summary>The paint on the side of a board that faces <paramref name="front"/>.</summary>
        private static void AddFace(float3 middle, float3 right, float3 up, float3 front, float3 half, float4 uv)
        {
            float3 centre = middle + front * (half.z + kPaint);
            float3 a = right * half.x, b = up * half.y;
            // Lower left, upper left, upper right, lower right, as it is read.
            AddQuad(kFace, centre - a - b, centre - a + b, centre + a + b, centre + a - b, front, uv);
        }

        /// <summary>Four corners one after the other, the first with the left and lower end of
        /// <paramref name="uv"/>, the third with the right and upper one. Seen from the side it faces
        /// they have to go round clockwise; if they do not, the triangles are turned.</summary>
        private static void AddQuad(int part, float3 p0, float3 p1, float3 p2, float3 p3, float3 normal, float4 uv)
        {
            int first = s_Vertices.Count;
            s_Vertices.Add(p0);
            s_Vertices.Add(p1);
            s_Vertices.Add(p2);
            s_Vertices.Add(p3);
            for (int i = 0; i < 4; i++) s_Normals.Add(normal);
            s_Uvs.Add(new Vector2(uv.x, uv.y));
            s_Uvs.Add(new Vector2(uv.x, uv.w));
            s_Uvs.Add(new Vector2(uv.z, uv.w));
            s_Uvs.Add(new Vector2(uv.z, uv.y));
            bool clockwise = math.dot(math.cross(p1 - p0, p2 - p0), normal) > 0f;
            List<int> triangles = s_Triangles[part];
            triangles.Add(first);
            triangles.Add(first + (clockwise ? 1 : 2));
            triangles.Add(first + (clockwise ? 2 : 1));
            triangles.Add(first);
            triangles.Add(first + (clockwise ? 2 : 3));
            triangles.Add(first + (clockwise ? 3 : 2));
        }
    }
}
