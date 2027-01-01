using System.Collections.Generic;
using Game.Areas;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Topology;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>
    /// Builds the block of a raised island: part 0 is the kerb, with the sides all round and the ring of
    /// stones on top, part 1 the surface inside it. The outline lies on the road, so the top follows its
    /// slope. Main thread only.
    /// </summary>
    internal static class IslandMesh
    {
        public const int kKerb = 0;
        public const int kSurface = 1;

        // The sides go this far into the road, so that no gap shows where it is not quite flat.
        private const float kFootM = 0.3f;
        // The surface lies this far below the kerb stones around it.
        private const float kSurfaceDropM = 0.02f;
        // Two sides that turn less into each other than this are shaded as one curve.
        private const float kSmoothTurn = 0.82f;

        private static readonly List<Vector3> s_Vertices = new List<Vector3>();
        private static readonly List<Vector3> s_Normals = new List<Vector3>();
        private static readonly List<Vector2> s_Uvs = new List<Vector2>();
        private static readonly List<int>[] s_Triangles = { new List<int>(), new List<int>() };

        /// <param name="ring">The outline on the road, seen from <paramref name="origin"/> after
        /// this.</param>
        /// <param name="kerbPictures">Pictures of the kerb in a metre.</param>
        /// <param name="surfacePictures">Pictures of the surface in a metre.</param>
        public static Mesh Build(float3[] ring, float3 origin, float height, float kerbWidth, float kerbPictures, float surfacePictures)
        {
            s_Vertices.Clear();
            s_Normals.Clear();
            s_Uvs.Clear();
            s_Triangles[kKerb].Clear();
            s_Triangles[kSurface].Clear();

            var foot = new float3[ring.Length];
            for (int i = 0; i < ring.Length; i++) foot[i] = ring[i] - origin;
            bool left = PolygonUtils.SignedAreaXZ(new List<float3>(foot)) > 0f;
            var up = new float3(0f, 1f, 0f);
            float3 top = up * height;

            AddSides(foot, left, top, kerbPictures);
            if (kerbWidth > 0f) AddStones(foot, IslandGeometry.Inset(foot, kerbWidth), top, kerbPictures);
            AddSurface(foot, left, kerbWidth > 0f ? top - up * kSurfaceDropM : top, surfacePictures);

            var mesh = new Mesh { name = "TrafficLanesMarkings Island", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(s_Vertices);
            mesh.SetNormals(s_Normals);
            mesh.SetUVs(0, s_Uvs);
            mesh.subMeshCount = s_Triangles.Length;
            mesh.SetTriangles(s_Triangles[kKerb], kKerb);
            mesh.SetTriangles(s_Triangles[kSurface], kSurface);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddSides(float3[] foot, bool left, float3 top, float pictures)
        {
            int count = foot.Length;
            var outwards = new float3[count];
            for (int i = 0; i < count; i++)
            {
                float2 along = math.normalizesafe(foot[(i + 1) % count].xz - foot[i].xz);
                outwards[i] = left ? new float3(along.y, 0f, -along.x) : new float3(-along.y, 0f, along.x);
            }
            float3 down = new float3(0f, -kFootM, 0f);
            float at = 0f;
            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                float length = math.distance(foot[i].xz, foot[next].xz);
                float3 from = Smooth(outwards[i], outwards[(i + count - 1) % count]);
                float3 to = Smooth(outwards[i], outwards[next]);
                float2 low = new float2(at, -kFootM) * pictures, high = new float2(at + length, top.y) * pictures;
                AddQuad(foot[i] + down, foot[i] + top, foot[next] + top, foot[next] + down, from, to,
                    low, new float2(low.x, high.y), high, new float2(high.x, low.y));
                at += length;
            }
        }

        private static float3 Smooth(float3 side, float3 beside) => math.dot(side, beside) > kSmoothTurn ? math.normalize(side + beside) : side;

        /// <summary>The ring of stones on top, and its low inner edge.</summary>
        private static void AddStones(float3[] outer, float3[] inner, float3 top, float pictures)
        {
            int count = outer.Length;
            var up = new float3(0f, 1f, 0f);
            float3 drop = new float3(0f, kSurfaceDropM * 2f, 0f);
            float at = 0f;
            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                float length = math.distance(outer[i].xz, outer[next].xz);
                float from = at * pictures, to = (at + length) * pictures;
                float widthFrom = math.distance(outer[i].xz, inner[i].xz) * pictures, widthTo = math.distance(outer[next].xz, inner[next].xz) * pictures;
                AddQuad(outer[i] + top, inner[i] + top, inner[next] + top, outer[next] + top, up, up,
                    new float2(from, 0f), new float2(from, widthFrom), new float2(to, widthTo), new float2(to, 0f));
                float3 inwards = math.normalizesafe(new float3(inner[i].x + inner[next].x - outer[i].x - outer[next].x, 0f, inner[i].z + inner[next].z - outer[i].z - outer[next].z), up);
                AddQuad(inner[i] + top - drop, inner[i] + top, inner[next] + top, inner[next] + top - drop, inwards, inwards,
                    new float2(from, 0f), new float2(from, drop.y * pictures), new float2(to, drop.y * pictures), new float2(to, 0f));
                at += length;
            }
        }

        private static void AddSurface(float3[] foot, bool left, float3 top, float pictures)
        {
            int first = s_Vertices.Count;
            var normals = new float3[foot.Length];
            List<int> into = s_Triangles[kSurface];
            using (var points = new NativeArray<float3>(foot, Allocator.Temp))
            using (var triangles = new NativeList<Triangle>(2 * foot.Length, Allocator.Temp))
            {
                if (MarkingAreaTriangulationSystem.EarClip(points, left, triangles))
                {
                    for (int i = 0; i < triangles.Length; i++) AddTriangle(triangles[i].m_Indices);
                }
                else
                {
                    // An outline that crosses itself: all corners from the first one.
                    for (int i = 2; i < foot.Length; i++) AddTriangle(new int3(0, i - 1, i));
                }
            }
            for (int i = 0; i < foot.Length; i++)
                AddVertex(foot[i] + top, math.normalizesafe(normals[i], new float3(0f, 1f, 0f)), foot[i].xz * pictures);

            void AddTriangle(int3 corners)
            {
                float3 normal = math.cross(foot[corners.y] - foot[corners.x], foot[corners.z] - foot[corners.x]);
                if (math.lengthsq(normal) < 1e-10f) return;
                // Seen from above they go round clockwise.
                if (normal.y < 0f)
                {
                    corners = corners.xzy;
                    normal = -normal;
                }
                for (int c = 0; c < 3; c++)
                {
                    into.Add(first + corners[c]);
                    normals[corners[c]] += normal;
                }
            }
        }

        private static void AddVertex(float3 position, float3 normal, float2 uv)
        {
            s_Vertices.Add(position);
            s_Normals.Add(normal);
            s_Uvs.Add(uv);
        }

        /// <summary>Four corners of the kerb one after the other, the first two at one end with the
        /// normal <paramref name="from"/>, the others at the other end with <paramref name="to"/>. The
        /// triangles are turned to the side it faces.</summary>
        private static void AddQuad(float3 p0, float3 p1, float3 p2, float3 p3, float3 from, float3 to, float2 uv0, float2 uv1, float2 uv2, float2 uv3)
        {
            int first = s_Vertices.Count;
            AddVertex(p0, from, uv0);
            AddVertex(p1, from, uv1);
            AddVertex(p2, to, uv2);
            AddVertex(p3, to, uv3);
            Add(0, 1, 2);
            Add(0, 2, 3);

            void Add(int a, int b, int c)
            {
                float3 normal = math.cross((float3)s_Vertices[first + b] - (float3)s_Vertices[first + a], (float3)s_Vertices[first + c] - (float3)s_Vertices[first + a]);
                // Where the kerbs of two sides meet, one of the two has no size.
                if (math.lengthsq(normal) < 1e-10f) return;
                bool turned = math.dot(normal, from + to) < 0f;
                List<int> triangles = s_Triangles[kKerb];
                triangles.Add(first + a);
                triangles.Add(first + (turned ? c : b));
                triangles.Add(first + (turned ? b : c));
            }
        }
    }
}
