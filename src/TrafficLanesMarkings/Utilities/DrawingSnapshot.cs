using System;
using System.Collections.Generic;
using Unity.Entities;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// What is drawn on a junction or road, to put back after a change that is refused: everything the
    /// marking editor and a paste write. Within one frame, before the topology systems have seen the
    /// change; they then find what they built last. Main thread.
    /// </summary>
    public sealed class DrawingSnapshot
    {
        private readonly List<Action> _restore = new List<Action>();

        public DrawingSnapshot(EntityManager em, Entity owner)
        {
            Keep<MarkingLine>(em, owner);
            Keep<MarkingSegment>(em, owner);
            Keep<MarkingArea>(em, owner);
            Keep<MarkingAreaVertex>(em, owner);
            Keep<MarkingAreaPiece>(em, owner);
            Keep<MarkingAreaPieceVertex>(em, owner);
            Keep<MarkingPointOffset>(em, owner);
            Keep<MarkingSymbol>(em, owner);
            Keep<MarkingApproach>(em, owner);
            Keep<MarkingEdgeLine>(em, owner);
            bool hidden = em.HasComponent<MarkingOverride>(owner);
            MarkingOverride before = hidden ? em.GetComponentData<MarkingOverride>(owner) : default;
            _restore.Add(() =>
            {
                if (!hidden)
                {
                    if (em.HasComponent<MarkingOverride>(owner)) em.RemoveComponent<MarkingOverride>(owner);
                }
                else if (em.HasComponent<MarkingOverride>(owner)) em.SetComponentData(owner, before);
                else em.AddComponentData(owner, before);
            });
        }

        private void Keep<T>(EntityManager em, Entity owner) where T : unmanaged, IBufferElementData
        {
            T[] before = em.HasBuffer<T>(owner) ? em.GetBuffer<T>(owner, isReadOnly: true).AsNativeArray().ToArray() : null;
            _restore.Add(() =>
            {
                if (before == null)
                {
                    if (em.HasBuffer<T>(owner)) em.RemoveComponent<T>(owner);
                    return;
                }
                var buffer = em.HasBuffer<T>(owner) ? em.GetBuffer<T>(owner) : em.AddBuffer<T>(owner);
                buffer.Clear();
                for (int i = 0; i < before.Length; i++) buffer.Add(before[i]);
            });
        }

        public void Restore()
        {
            for (int i = 0; i < _restore.Count; i++) _restore[i]();
        }
    }
}
