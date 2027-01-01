using Colossal.Serialization.Entities;
using Game;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace TrafficLanesMarkings.Systems.Infoviews
{
    /// <summary>What a road or building gets in a view: a legend row and the place on its
    /// gradient.</summary>
    public struct InfoviewColor
    {
        public byte row;
        public byte value;
    }

    /// <summary>
    /// Works out what one of TLM's info views shows, for <see cref="InfoviewColorSystem"/>. The jobs
    /// run in the background for as many frames as they need, while the last result stays on screen.
    /// Nothing runs while the view is closed.
    ///
    /// Rendering, where the tags of what changed in this frame are still there.
    /// </summary>
    public abstract partial class InfoviewDataSystem : GameSystemBase
    {
        private InfoviewPrefabSystem _infoviews;
        private NativeHashMap<Entity, InfoviewColor> _shown;
        private NativeHashMap<Entity, InfoviewColor> _made;
        private JobHandle _readers;
        private JobHandle _work;
        private bool _open;
        private bool _working;
        // The work under way belongs to a view that was closed, or to the city before this one.
        private bool _discard;
        private bool _stale;
        private float _nextStart;

        protected abstract InfoviewKind Kind { get; }

        /// <summary>The shortest time from one start of the work to the next, in seconds.</summary>
        protected abstract float PauseS { get; }

        /// <summary>Whether something changed in this frame. Asked every frame while the view is open.</summary>
        protected abstract bool HasChanged();

        /// <summary>Starts the jobs that fill the empty or outdated <paramref name="colors"/>. Main
        /// thread; the last work is done.</summary>
        protected abstract JobHandle Start(NativeHashMap<Entity, InfoviewColor> colors);

        /// <summary>The last result, empty while there is none. Jobs may read it when they are
        /// announced with <see cref="AddReader"/>.</summary>
        public NativeHashMap<Entity, InfoviewColor> Colors => _shown;

        public void AddReader(JobHandle handle) => _readers = handle;

        protected override void OnCreate()
        {
            base.OnCreate();
            _infoviews = World.GetOrCreateSystemManaged<InfoviewPrefabSystem>();
            _shown = new NativeHashMap<Entity, InfoviewColor>(64, Allocator.Persistent);
            _made = new NativeHashMap<Entity, InfoviewColor>(64, Allocator.Persistent);
        }

        protected override void OnDestroy()
        {
            _readers.Complete();
            _work.Complete();
            _shown.Dispose();
            _made.Dispose();
            base.OnDestroy();
        }

        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            Close();
        }

        protected override void OnUpdate()
        {
            if (_infoviews.Active != Kind)
            {
                Close();
                return;
            }
            if (!_open)
            {
                _open = true;
                _stale = true;
                _nextStart = 0f;
            }
            if (HasChanged()) _stale = true;

            if (_working && _work.IsCompleted)
            {
                _work.Complete();
                _working = false;
                if (!_discard)
                {
                    _readers.Complete();
                    (_shown, _made) = (_made, _shown);
                }
                _discard = false;
            }

            float now = UnityEngine.Time.unscaledTime;
            if (!_stale || _working || now < _nextStart) return;
            _stale = false;
            _working = true;
            _nextStart = now + PauseS;
            _work = Start(_made);
        }

        private void Close()
        {
            if (!_open) return;
            _open = false;
            _discard = _working;
            _readers.Complete();
            _shown.Clear();
        }
    }
}
