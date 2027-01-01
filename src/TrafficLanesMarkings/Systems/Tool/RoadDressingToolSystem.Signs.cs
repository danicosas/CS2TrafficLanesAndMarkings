using System;
using System.Collections.Generic;
using Game.Input;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Signs;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // The page for the signs that stand by themselves: guide signs, exit signs and street names
    // (RoadSignSystem). A click selects the sign under the cursor; the window then changes its texts or
    // hides it, each at once. What is changed is a RoadSignEdit on the junction the sign is about. The
    // selection is kept by what the sign is known by, because a changed sign is made anew.
    public partial class RoadDressingToolSystem
    {
        public const string kHintSigns = "roadDressing.signs";
        public const string kHintSignSelected = "roadDressing.signs.selected";
        public const string kHintSignsReset = "roadDressing.signs.reset";
        public const string kMsgNoSign = "roadDressing.signs.none";
        public const string kMsgSignsOff = "roadDressing.signs.off";

        private RoadSignSystem _signSystem;
        private RoadSignRenderSystem _signRender;
        private RoadSign _pointedSign;
        private RoadSign _selectedSign;
        private RoadSignId _selectedSignId;
        private readonly List<RoadSign> _signList = new List<RoadSign>();
        // From the window; carried out in the next update of the tool.
        private readonly List<Action> _signRequests = new List<Action>();
        // Where signs the player changed stand near the camera.
        private readonly List<float3> _changedSigns = new List<float3>();

        /// <summary>A sign is selected.</summary>
        public bool HasSign => _selectedSign != null;

        /// <summary>Signs are switched on: in the city settings, and of some kind in the
        /// options.</summary>
        public bool AreSignsOn => _signSystem.IsOn;

        /// <summary>The selected sign, or null.</summary>
        internal RoadSign SelectedSign => _selectedSign;

        private void CreateSigns()
        {
            _signSystem = World.GetOrCreateSystemManaged<RoadSignSystem>();
            _signRender = World.GetOrCreateSystemManaged<RoadSignRenderSystem>();
        }

        private void UpdateSigns()
        {
            _pointedSign = null;
            for (int i = 0; i < _signRequests.Count; i++) _signRequests[i]();
            if (_signRequests.Count > 0) _nextRefresh = 0f;
            _signRequests.Clear();
            // It was made anew, or is gone.
            if (HasSign) _selectedSign = _signSystem.Find(_selectedSignId);
            // Signs over a road stand against the sky, where the game's own search hits nothing.
            // There are none in tunnels, and the underground view does not draw the others.
            if (!InputManager.instance.mouseOverUI && !Underground) _pointedSign = _signRender.Pick();
        }

        private void DeselectSign()
        {
            _selectedSign = null;
            _signRequests.Clear();
        }

        private void ClickSign()
        {
            if (_pointedSign == null)
            {
                ShowMessage(_signSystem.IsOn ? kMsgNoSign : kMsgSignsOff);
                return;
            }
            if (ResetPicked)
            {
                if (!RoadSignUtils.Reset(EntityManager, _pointedSign.id)) ShowMessage(kMsgNothingChanged);
                _nextRefresh = 0f;
                return;
            }
            _selectedSign = _pointedSign;
            _selectedSignId = _pointedSign.id;
        }

        // ----- what the window does with the selected sign --------------------------------

        public void SetSignText(int part, string text)
        {
            if (part >= 0 && part < RoadSignEdit.kHide) RequestSign(id => RoadSignUtils.SetText(EntityManager, id, (byte)part, text));
        }

        public void SetSignHidden(bool hidden) => RequestSign(id => RoadSignUtils.SetHidden(EntityManager, id, hidden));

        public void ResetSign() => RequestSign(id => RoadSignUtils.Reset(EntityManager, id));

        private void RequestSign(Action<RoadSignId> change)
        {
            if (!HasSign) return;
            RoadSignId id = _selectedSignId;
            _signRequests.Add(() => change(id));
        }

        // ----- overlays ---------------------------------------------------------------

        private void CollectSignRings(List<HoverRing> rings)
        {
            if (IsRefreshDue(out float3 center))
            {
                _changedSigns.Clear();
                _signList.Clear();
                _signSystem.CollectSigns(_signList);
                for (int i = 0; i < _signList.Count && _changedSigns.Count < kMaxDressedRings; i++)
                    if (!Underground && _signList[i].edited && math.distancesq(_signList[i].position, center) <= kRingMaxDistance * kRingMaxDistance) _changedSigns.Add(_signList[i].position);
                _signList.Clear();
            }
            for (int i = 0; i < _changedSigns.Count; i++)
                rings.Add(new HoverRing { position = _changedSigns[i], diameter = kPlaceRingDiameter, style = HoverRingStyle.Selected });
            if (HasSign) AddSignRing(rings, _selectedSign, HoverRingStyle.Selected);
            if (_pointedSign != null && _pointedSign != _selectedSign) AddSignRing(rings, _pointedSign, PointedStyle);
        }

        private static void AddSignRing(List<HoverRing> rings, RoadSign sign, HoverRingStyle style)
            => rings.Add(new HoverRing { position = sign.position, diameter = math.clamp(sign.size, kPlaceRingDiameter, 30f), style = style });
    }
}
