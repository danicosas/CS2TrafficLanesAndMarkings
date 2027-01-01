using System.Collections.Generic;
using Game;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.Prefabs;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>
    /// Keeps the options for the automatic lines in force when another mod, or the game itself,
    /// paints the markings instead of TLM's pass (ModConflicts). The markings of every option are in
    /// the lists of the lanes (SecondaryNetLane) for good, and only TLM's pass knows which of them
    /// are switched off; any other pass paints all it finds there. So while another one paints, the
    /// lists are made to say what TlmAutoLines would: a marking whose option is off is taken out,
    /// and a white edge line is not mirrored while the yellow left line is on. Once TLM's pass
    /// paints again, everything is put back.
    ///
    /// Only entries of the lists change, no prefab is refreshed (see EdgeLineCloneSystem).
    /// Modification1, so before any pass of the same frame, and every frame meanwhile: the clones
    /// enter the lists a frame after they are made.
    /// </summary>
    public partial class AutoLineListSystem : GameSystemBase
    {
        // An entry as it was before it was taken out or changed.
        private struct Change
        {
            public Entity lane;
            public SecondaryNetLane entry;
        }

        private EdgeLineCloneSystem _edgeLines;
        private ParkingLineCloneSystem _parkingLines;
        private EntityQuery _laneQuery;
        private readonly List<Change> _changes = new List<Change>();
        // The options the changes were made for.
        private int _switches;

        protected override void OnCreate()
        {
            base.OnCreate();
            _edgeLines = World.GetOrCreateSystemManaged<EdgeLineCloneSystem>();
            _parkingLines = World.GetOrCreateSystemManaged<ParkingLineCloneSystem>();
            _laneQuery = GetEntityQuery(ComponentType.ReadOnly<SecondaryNetLane>());
        }

        protected override void OnUpdate()
        {
            bool tlmPaints = ModConflicts.TlmPaintsMarkings;
            if (tlmPaints && _changes.Count == 0) return;
            int switches = AutoLineOptions.Current.Switches;
            if (tlmPaints || switches != _switches) PutBack();
            if (tlmPaints) return;
            _switches = switches;
            Apply();
        }

        private void Apply()
        {
            var lines = CustomSecondaryLaneSystem.TlmAutoLines.Get(_edgeLines, _parkingLines);
            using (var lanes = _laneQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < lanes.Length; i++)
                {
                    var entries = EntityManager.GetBuffer<SecondaryNetLane>(lanes[i], isReadOnly: true);
                    for (int j = entries.Length - 1; j >= 0; j--)
                    {
                        SecondaryNetLane entry = entries[j];
                        SecondaryNetLane kept = entry;
                        lines.KeepToSide(ref kept);
                        bool off = lines.IsOff(entry.m_Lane);
                        if (!off && kept.m_Flags == entry.m_Flags) continue;
                        _changes.Add(new Change { lane = lanes[i], entry = entry });
                        entries = EntityManager.GetBuffer<SecondaryNetLane>(lanes[i]);
                        if (off) entries.RemoveAt(j);
                        else entries[j] = kept;
                    }
                }
            }
        }

        private void PutBack()
        {
            for (int i = 0; i < _changes.Count; i++)
            {
                Change change = _changes[i];
                if (!EntityManager.Exists(change.entry.m_Lane) || !EntityManager.HasBuffer<SecondaryNetLane>(change.lane)) continue;
                var entries = EntityManager.GetBuffer<SecondaryNetLane>(change.lane);
                int at = IndexOf(entries, change.entry);
                if (at >= 0) entries[at] = change.entry;
                else entries.Add(change.entry);
            }
            _changes.Clear();
        }

        // The entry itself, mirrored or not. Two equal entries would paint a line twice, which
        // crashes the game (see EdgeLineCloneSystem.ApplyOrUpdate).
        private static int IndexOf(DynamicBuffer<SecondaryNetLane> entries, SecondaryNetLane entry)
        {
            for (int i = 0; i < entries.Length; i++)
                if (entries[i].m_Lane == entry.m_Lane && ((entries[i].m_Flags ^ entry.m_Flags) & ~SecondaryNetLaneFlags.CanFlipSides) == 0) return i;
            return -1;
        }
    }
}
