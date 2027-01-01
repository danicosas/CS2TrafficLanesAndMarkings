using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Mathematics;
using Game.Common;
using Game.Input;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// Base class for every TLM tool. It owns what all of them share:
    ///
    ///   - the registry the toolbar (TLMUISystem) and the hotkeys (<see cref="TLMToolHotkeySystem"/>)
    ///     read, so a new tool only has to exist to get a toolbar button and a toggle hotkey;
    ///   - enabling the vanilla apply / secondary apply / cancel actions while the tool runs;
    ///   - the road-network raycast and the cursor state derived from it;
    ///   - the underground view, in which the tool works on tunnels instead of the surface;
    ///   - the input order of one frame: cancel steps back one state and closes the tool when
    ///     there is nothing left to step back from, then right-click, then left-click;
    ///   - picking a junction under the cursor, and telling a right-click from a camera drag;
    ///   - what the shared overlays ask of a tool: ground rings (TLMToolOverlaySystem), world
    ///     icons, a hint key and a transient message (TLMUISystem.Overlay.cs).
    ///
    /// A tool overrides <see cref="OnToolUpdate"/>, <see cref="StepBack"/>, <see cref="OnClick"/>
    /// and, when it needs right-click, <see cref="OnSecondaryClick"/>.
    /// </summary>
    public abstract partial class TLMToolSystemBase : ToolBaseSystem
    {
        protected static readonly ILog log = Mod.log;

        private static readonly List<TLMToolSystemBase> s_Tools = new List<TLMToolSystemBase>();

        /// <summary>Every TLM tool, in creation order. That is the toolbar order.</summary>
        public static IReadOnlyList<TLMToolSystemBase> Tools => s_Tools;

        /// <summary>Short stable id the UI uses for this tool: icon, tooltip and the ToggleTool
        /// trigger are keyed by it. Must match an entry of TOOLS in the UI's toolbar.tsx.</summary>
        public abstract string ToolKey { get; }

        /// <summary>Name of the <see cref="TLMSetting"/> keyboard action that toggles this tool,
        /// or null for a tool without a hotkey.</summary>
        public virtual string ToggleActionName => null;

        public bool IsActive => m_ToolSystem.activeTool == this;

        /// <summary>Key of the hint the tool box shows for the tool's current step, or null for
        /// none. The UI maps it to text lines (HINTS in mods/toolbar.tsx), so a new key needs
        /// an entry there.</summary>
        public virtual string HintKey => null;

        /// <summary>Key of a short message for the player, shown in the hints panel for a few
        /// seconds: why a click was refused, for example. Null when there is none. The UI maps
        /// it to text (MESSAGES in mods/toolbar.tsx).</summary>
        public string MessageKey => _messageKey != null && UnityEngine.Time.realtimeSinceStartup < _messageUntil ? _messageKey : null;

        private const float kMessageSeconds = 4f;
        private string _messageKey;
        private float _messageUntil;
        // One that names lanes and roads takes longer to read.
        private const float kLongMessageSeconds = 12f;
        private string _messageDetail;

        /// <summary>What the message on show says about this very case, put in its text at
        /// "{detail}"; empty for most messages.</summary>
        public string MessageDetail => MessageKey != null ? _messageDetail ?? "" : "";

        /// <summary>Shows a message in the hints panel for a few seconds.</summary>
        protected void ShowMessage(string messageKey)
        {
            _messageKey = messageKey;
            _messageDetail = null;
            _messageUntil = UnityEngine.Time.realtimeSinceStartup + kMessageSeconds;
        }

        /// <summary>Shows a message with the names of what it is about (<see cref="MessageDetail"/>),
        /// for longer.</summary>
        protected void ShowMessage(string messageKey, string detail)
        {
            _messageKey = messageKey;
            _messageDetail = detail;
            _messageUntil = UnityEngine.Time.realtimeSinceStartup + kLongMessageSeconds;
        }

        /// <summary>False while the cursor is over nothing the raycast accepts.</summary>
        protected bool HitSomething { get; private set; }
        /// <summary>Entity under the cursor, or Entity.Null: also beside the tunnels in the
        /// underground view, where there is no terrain to hit.</summary>
        protected Entity HitEntity { get; private set; }
        /// <summary>Raycast hit position; zero when nothing is hit. Beside the tunnels in the
        /// underground view: the place at the height of the last hit.</summary>
        public float3 CursorWorldPos { get; private set; }
        /// <summary>Node under the cursor, or Entity.Null.</summary>
        public Entity HoveredNode { get; private set; }

        /// <summary>Underground view on: the raycast reaches tunnels and subways instead of the
        /// surface, and the game draws them (UndergroundViewSystem reads requireUnderground). Off
        /// whenever the tool opens. Switched by TLM's own key (<see cref="UndergroundViewKey"/>),
        /// and the way the game's default tool does it: the underground button of the toolbar
        /// and the elevation keys come in through SetUnderground / ElevationUp / ElevationDown /
        /// ElevationScroll (DefaultToolSystem.cs:758-777).</summary>
        public bool Underground { get; private set; }

        private UndergroundViewKey _undergroundKey;
        // Height of the last raycast hit, for the cursor beside the tunnels.
        private float _lastHitHeight;

        /// <summary>The key that switches the underground view, as the player reads it; empty
        /// when it has none.</summary>
        public string UndergroundKeyText => _undergroundKey.Text;

        public override bool allowUnderground => true;

        public override void SetUnderground(bool underground)
        {
            if (Underground == underground || !IsActive) return;
            Underground = underground;
            OnViewSwitched();
        }

        /// <summary>Called when the underground view goes on or off. A tool that keeps a list of
        /// what it shows near the camera has it collected again here.</summary>
        protected virtual void OnViewSwitched() { }

        /// <summary>The underground view is on in the TLM tool that is open.</summary>
        public static bool IsUndergroundShown
        {
            get
            {
                // It is off in every tool that is closed.
                for (int i = 0; i < s_Tools.Count; i++)
                {
                    if (s_Tools[i].Underground) return true;
                }
                return false;
            }
        }

        /// <summary>Whether the overlays show what is set on this road, track or junction: on the
        /// surface always, in the underground view only for tunnels and lowered roads, as in
        /// TM:PE.</summary>
        internal static bool IsInView(EntityManager em, Entity net) => !IsUndergroundShown || SpeedLimitUtils.IsUnderground(em, net);

        public override void ElevationUp() => SetUnderground(false);

        public override void ElevationDown() => SetUnderground(true);

        public override void ElevationScroll() => SetUnderground(!Underground);

        /// <summary>True in the frame the right mouse button comes back up after a click: the
        /// mouse hardly moved and the button was not held. A right-drag turns the camera, so
        /// tools that close or deselect on right-click use this, not the button press.</summary>
        protected bool RightClicked { get; private set; }

        // A click on a road this close to one of its ends counts as a click on that junction.
        private const float kEdgeEndSnap = 8f;
        protected const float kClickMaxPixels = 6f;
        private const float kClickMaxSeconds = 0.35f;
        private bool _rightDown;
        private UnityEngine.Vector3 _rightDownPosition;
        private float _rightDownTime;

        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab) => false;

        protected override void OnCreate()
        {
            base.OnCreate();
            _undergroundKey = new UndergroundViewKey();
            s_Tools.Add(this);
        }

        protected override void OnDestroy()
        {
            s_Tools.Remove(this);
            _undergroundKey.Dispose();
            base.OnDestroy();
        }

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            ClearCursor();
            // The base UpdateActions is empty, so applyAction and friends stay disabled from the
            // last ResetActions and clicks do nothing. Enable them the way DefaultToolSystem does,
            // minus its internal DeferStateUpdating batching, which isn't accessible from a mod.
            applyAction.shouldBeEnabled = true;
            secondaryApplyAction.shouldBeEnabled = true;
            cancelAction.shouldBeEnabled = true;
            Underground = false;
            requireUnderground = false;
            OnToolActivated();
            log.Debug($"{GetType().Name}: activated");
        }

        protected override void OnStopRunning()
        {
            log.Debug($"{GetType().Name}: deactivated");
            OnToolDeactivated();
            ClearCursor();
            _undergroundKey.Release();
            Underground = false;
            requireUnderground = false;
            base.OnStopRunning();
        }

        private void ClearCursor()
        {
            HitSomething = false;
            HitEntity = Entity.Null;
            CursorWorldPos = float3.zero;
            HoveredNode = Entity.Null;
            _messageKey = null;
            _rightDown = false;
            RightClicked = false;
        }

        private void UpdateRightClick()
        {
            RightClicked = false;
            if (secondaryApplyAction.WasPressedThisFrame())
            {
                _rightDown = true;
                _rightDownPosition = InputManager.instance.mousePosition;
                _rightDownTime = UnityEngine.Time.realtimeSinceStartup;
            }
            else if (_rightDown && secondaryApplyAction.WasReleasedThisFrame())
            {
                _rightDown = false;
                UnityEngine.Vector3 moved = InputManager.instance.mousePosition - _rightDownPosition;
                RightClicked = moved.sqrMagnitude <= kClickMaxPixels * kClickMaxPixels
                               && UnityEngine.Time.realtimeSinceStartup - _rightDownTime <= kClickMaxSeconds;
            }
        }

        /// <summary>The node under the cursor, or the nearer end of the road under the cursor
        /// when the cursor is close to that end. Entity.Null out on the open road.</summary>
        protected Entity ResolveHoveredJunction()
        {
            if (HoveredNode != Entity.Null) return HoveredNode;
            if (!HitSomething) return Entity.Null;
            return JunctionUtils.NearestEnd(EntityManager, HitEntity, CursorWorldPos, kEdgeEndSnap);
        }

        /// <summary>Roads and tracks on and above ground, nodes included; tunnels and subways
        /// instead while the underground view is on (the masks the game's net tool uses for
        /// the two, NetToolSystem.cs:6398-6405). The terrain is then left out, as in the game's
        /// tools: it lies over every tunnel, and the nearest hit wins (RaycastResult.cs). A tool
        /// that needs something else overrides this and still calls the base first.</summary>
        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            m_ToolRaycastSystem.typeMask = Underground ? TypeMask.Net : TypeMask.Net | TypeMask.Terrain;
            m_ToolRaycastSystem.netLayerMask = Layer.Road | Layer.PublicTransportRoad | Layer.SubwayTrack | Layer.TrainTrack | Layer.TramTrack;
            m_ToolRaycastSystem.raycastFlags |= RaycastFlags.SubElements;
            m_ToolRaycastSystem.collisionMask = Underground
                ? CollisionMask.Underground
                : CollisionMask.OnGround | CollisionMask.Overground;
        }

        protected sealed override JobHandle OnUpdate(JobHandle inputDeps)
        {
            SetUnderground(_undergroundKey.Update(Underground));
            requireUnderground = Underground;
            HitSomething = GetRaycastResult(out Entity hitEntity, out RaycastHit hit);
            HitEntity = HitSomething ? hitEntity : Entity.Null;
            CursorWorldPos = HitSomething ? hit.m_HitPosition : float3.zero;
            HoveredNode = HitSomething && EntityManager.HasComponent<Node>(hitEntity) ? hitEntity : Entity.Null;
            if (HitSomething) _lastHitHeight = CursorWorldPos.y;
            else if (Underground && TryGetPlaceBesideTunnels(out float3 place))
            {
                HitSomething = true;
                CursorWorldPos = place;
            }
            UpdateRightClick();

            OnToolUpdate();
            HandleInput();
            return OnPreviewUpdate(inputDeps);
        }

        /// <summary>The cursor in the underground view where there is no tunnel. On the surface the
        /// terrain is hit there; here it is the level of the last hit, so that what follows the
        /// cursor, such as a line being drawn, goes on at the depth of the tunnels.</summary>
        private bool TryGetPlaceBesideTunnels(out float3 place)
        {
            place = float3.zero;
            var camera = UnityEngine.Camera.main;
            if (camera == null || !InputManager.instance.controlOverWorld) return false;
            Line3.Segment ray = ToolRaycastSystem.CalculateRaycastLine(camera);
            if (!MathUtils.Intersect(ray.y, _lastHitHeight, out float t)) return false;
            place = MathUtils.Position(ray, t);
            return true;
        }

        private void HandleInput()
        {
            if (cancelAction.WasPressedThisFrame())
            {
                if (!StepBack())
                {
                    log.Debug($"{GetType().Name}: cancel with nothing to step back from, closing");
                    CloseTool();
                }
                return;
            }

            if (secondaryApplyAction.WasPressedThisFrame() && OnSecondaryClick())
                return;

            if (applyAction.WasPressedThisFrame())
                OnClick();
        }

        /// <summary>Called last in every update; sets what the game does with the preview
        /// entities of this frame (<see cref="ToolBaseSystem.applyMode"/>). A tool without a
        /// preview only throws away, in its first frame, what the tool before it left. Tools
        /// that build derive from <see cref="NetworkToolSystemBase"/>.</summary>
        protected virtual JobHandle OnPreviewUpdate(JobHandle inputDeps)
        {
            applyMode = m_ForceUpdate ? ApplyMode.Clear : ApplyMode.None;
            return inputDeps;
        }

        /// <summary>Activates this tool, or closes it when it is already the active one.</summary>
        public void Toggle(string source)
        {
            if (IsActive)
            {
                log.Debug($"{source}: closing {GetType().Name}");
                CloseTool();
            }
            else
            {
                log.Debug($"{source}: activating {GetType().Name}");
                m_ToolSystem.activeTool = this;
            }
        }

        /// <summary>Hands control back to the game's default tool.</summary>
        protected void CloseTool()
        {
            m_ToolSystem.activeTool = m_DefaultToolSystem;
        }

        /// <summary>Called when the tool becomes the active tool, after the vanilla actions are
        /// enabled. Reset selection state and enable the tool's own hotkeys here.</summary>
        protected virtual void OnToolActivated() { }

        /// <summary>Called when the tool stops being the active tool.</summary>
        protected virtual void OnToolDeactivated() { }

        /// <summary>Called every frame the tool is active, after the cursor state is refreshed
        /// and before any click is handled. Hover tests and the tool's own hotkeys go here.</summary>
        protected virtual void OnToolUpdate() { }

        /// <summary>Cancel (Esc) was pressed. Undo the most recent step of the tool's state and
        /// return true; return false when the tool is already in its initial state, which
        /// closes it.</summary>
        protected abstract bool StepBack();

        /// <summary>Left-click.</summary>
        protected abstract void OnClick();

        /// <summary>Right-click. Return true when the click was used; a left-click in the same
        /// frame is then ignored. The default steps back one state and never closes the
        /// tool.</summary>
        protected virtual bool OnSecondaryClick() => StepBack();

        /// <summary>Adds the circles TLMToolOverlaySystem draws on the ground for this tool:
        /// around what it is hovering and around what it has selected. Called every frame the
        /// tool is active.</summary>
        public virtual void CollectRings(List<HoverRing> rings) { }

        /// <summary>Adds this tool's world icons for the given pass. <paramref name="cameraPosition"/>
        /// lets the tool leave out what is too far away to matter. Called every frame by
        /// TLMUISystem: with <see cref="OverlayLevel.Active"/> while the tool is active, with
        /// <see cref="OverlayLevel.Persistent"/> while the tool box is open and it is not. Keep
        /// it cheap: cache anything that needs a search.</summary>
        public virtual void CollectIcons(OverlayLevel level, float3 cameraPosition, List<WorldIcon> icons) { }
    }
}
