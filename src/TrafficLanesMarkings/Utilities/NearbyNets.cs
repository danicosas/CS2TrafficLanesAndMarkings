using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Mathematics;
using Game.Common;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>Lists the roads, tracks and nodes near a place, from the game's own search tree.
    /// Main thread.</summary>
    public static class NearbyNets
    {
        private struct Iterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Bounds3 bounds;
            public NativeList<Entity> found;

            public bool Intersect(QuadTreeBoundsXZ other) => MathUtils.Intersect(other.m_Bounds, bounds);

            public void Iterate(QuadTreeBoundsXZ other, Entity entity)
            {
                if (MathUtils.Intersect(other.m_Bounds, bounds)) found.Add(entity);
            }
        }

        /// <summary>Puts what has its bounds within <paramref name="range"/> metres of the place,
        /// in each direction, into <paramref name="result"/>.</summary>
        public static void Collect(Game.Net.SearchSystem search, float3 place, float range, List<Entity> result)
            => Collect(search, new Bounds3(place - range, place + range), result);

        /// <summary>Puts what has its bounds within these into <paramref name="result"/>.</summary>
        public static void Collect(Game.Net.SearchSystem search, Bounds3 bounds, List<Entity> result)
        {
            result.Clear();
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = search.GetNetSearchTree(readOnly: true, out JobHandle treeJobs);
            treeJobs.Complete();
            var nets = new Iterator
            {
                bounds = bounds,
                found = new NativeList<Entity>(32, Allocator.Temp),
            };
            tree.Iterate(ref nets);
            for (int i = 0; i < nets.found.Length; i++) result.Add(nets.found[i]);
            nets.found.Dispose();
        }
    }
}
