using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Prefabs;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>
    /// Gives the painted lanes of lines with a look of their own (<see cref="LinePaint"/>) the marking
    /// prefab that has it (<see cref="LineLookSystem"/>). They are made with the prefab of their style,
    /// by <see cref="MarkingSegmentEmissionSystem"/> and <see cref="CustomSecondaryLaneSystem"/>, and a
    /// saved city has them with it too: this session's prefabs mean nothing to the next one, and a
    /// city opened without them would have lanes of an unknown prefab. That is why they come off while
    /// the game saves (<see cref="LinePaintSaveSystem"/>).
    ///
    /// First in Modification5: the lanes made in Modification4B are there, and the systems that list
    /// and draw new lanes have not seen them. Without such lines there is nothing to do.
    /// </summary>
    public partial class LinePaintSystem : GameSystemBase
    {
        private LineLookSystem _looks;
        // Lanes with a look that were made or used again in this frame, and all of them.
        private EntityQuery _changed;
        private EntityQuery _all;
        private bool _loaded;
        private int _seenVersion;
        private readonly List<Entity> _redrawn = new List<Entity>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _looks = World.GetOrCreateSystemManaged<LineLookSystem>();
            _changed = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<LinePaint>(), ComponentType.ReadOnly<PrefabRef>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            _all = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<LinePaint>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
        }

        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            _loaded = true;
        }

        protected override void OnUpdate()
        {
            bool all = _loaded || _seenVersion != _looks.Version;
            _loaded = false;
            _seenVersion = _looks.Version;
            EntityQuery query = all ? _all : _changed;
            if (query.IsEmptyIgnoreFilter) return;

            _redrawn.Clear();
            using var lanes = query.ToEntityArray(Allocator.Temp);
            using var paints = query.ToComponentDataArray<LinePaint>(Allocator.Temp);
            using var prefabs = query.ToComponentDataArray<PrefabRef>(Allocator.Temp);
            // Neighbours mostly look the same.
            LinePaint lastPaint = default;
            Entity lastStyle = Entity.Null, lastLook = Entity.Null;
            for (int i = 0; i < lanes.Length; i++)
            {
                LinePaint paint = paints[i];
                if (paint.lookPrefab != Entity.Null) continue;
                Entity stylePrefab = prefabs[i].m_Prefab;
                if (stylePrefab != lastStyle || paint.style != lastPaint.style || !paint.look.Equals(lastPaint.look))
                {
                    lastPaint = paint;
                    lastStyle = stylePrefab;
                    if (!_looks.TryGetPrefab(stylePrefab, paint.style, paint.look, out lastLook)) lastLook = Entity.Null;
                }
                if (lastLook == Entity.Null) continue;
                paint.stylePrefab = stylePrefab;
                paint.lookPrefab = lastLook;
                EntityManager.SetComponentData(lanes[i], paint);
                EntityManager.SetComponentData(lanes[i], new PrefabRef(lastLook));
                // One that is drawn already is to be drawn anew.
                if (!EntityManager.HasComponent<Created>(lanes[i]) && !EntityManager.HasComponent<Updated>(lanes[i])) _redrawn.Add(lanes[i]);
            }
            for (int i = 0; i < _redrawn.Count; i++) EntityManager.AddComponent<Updated>(_redrawn[i]);
        }

        /// <summary>Puts the style's prefab on every lane with a look, or the one with the look back.
        /// The game saves in between, within one frame, so nothing is drawn in between.</summary>
        internal void SetForSaving(bool saving)
        {
            if (_all.IsEmptyIgnoreFilter) return;
            using var lanes = _all.ToEntityArray(Allocator.Temp);
            using var paints = _all.ToComponentDataArray<LinePaint>(Allocator.Temp);
            for (int i = 0; i < lanes.Length; i++)
            {
                if (paints[i].lookPrefab == Entity.Null) continue;
                EntityManager.SetComponentData(lanes[i], new PrefabRef(saving ? paints[i].stylePrefab : paints[i].lookPrefab));
            }
        }
    }

    /// <summary>Before the game's systems that save a city: see <see cref="LinePaintSystem"/>.</summary>
    public partial class LinePaintSaveSystem : GameSystemBase
    {
        protected override void OnUpdate() => World.GetOrCreateSystemManaged<LinePaintSystem>().SetForSaving(true);
    }

    /// <summary>After the game's systems that save a city: see <see cref="LinePaintSystem"/>.</summary>
    public partial class LinePaintSavedSystem : GameSystemBase
    {
        protected override void OnUpdate() => World.GetOrCreateSystemManaged<LinePaintSystem>().SetForSaving(false);
    }
}
