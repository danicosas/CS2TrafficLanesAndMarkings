using System;
using TrafficLanesMarkings.Systems.Signs;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    /// <summary>A text on the selected sign: <c>automatic</c> is the name TLM found, <c>text</c> what
    /// the sign says.</summary>
    public class RoadSignTextVM
    {
        public int part;
        public string text = "";
        public string automatic = "";
    }

    /// <summary>The selected sign on the signs page of the Road Dressing window; mirrored by RoadSignVM
    /// in hooks/useRoadSigns.ts. <c>on</c>: signs are switched on. <c>kind</c>: a RoadSignKind, 0 while
    /// none is selected.</summary>
    public class RoadSignVM
    {
        public bool on;
        public int kind;
        public bool hidden;
        public bool edited;
        public RoadSignTextVM[] texts = Array.Empty<RoadSignTextVM>();
    }

    // The signs page of the Road Dressing window (mods/road-signs.tsx). The selection lives in
    // RoadDressingToolSystem.Signs.cs.
    public partial class TLMUISystem
    {
        private ValueBindingHelper<RoadSignVM> _roadSign;
        private ulong _lastRoadSignHash;

        private void CreateRoadSignBindings()
        {
            _roadSign = CreateBinding("GetRoadSign", new RoadSignVM());
            CreateTrigger<int, string>("SetRoadSignText", (part, text) => _dressingTool.SetSignText(part, text));
            CreateTrigger<bool>("SetRoadSignHidden", hidden => _dressingTool.SetSignHidden(hidden));
            CreateTrigger("ResetRoadSign", () => _dressingTool.ResetSign());
        }

        private void RefreshRoadSign()
        {
            bool active = _dressingTool.IsActive;
            bool on = active && _dressingTool.AreSignsOn;
            RoadSign sign = active ? _dressingTool.SelectedSign : null;
            var h = Fnv1a.Create();
            h.Add(on);
            h.Add(sign != null);
            if (sign != null)
            {
                h.Add((int)sign.id.kind);
                h.Add(sign.id.node);
                h.Add(sign.hidden);
                h.Add(sign.edited);
                for (int i = 0; i < sign.labels.Count; i++)
                {
                    h.Add((int)sign.labels[i].part);
                    h.Add(sign.labels[i].automatic.GetHashCode());
                    h.Add(sign.labels[i].shown.GetHashCode());
                }
            }
            if (h.Value == _lastRoadSignHash) return;
            _lastRoadSignHash = h.Value;

            var vm = new RoadSignVM { on = on };
            if (sign != null)
            {
                vm.kind = (int)sign.id.kind;
                vm.hidden = sign.hidden;
                vm.edited = sign.edited;
                vm.texts = new RoadSignTextVM[sign.labels.Count];
                for (int i = 0; i < vm.texts.Length; i++)
                    vm.texts[i] = new RoadSignTextVM { part = sign.labels[i].part, text = sign.labels[i].shown, automatic = sign.labels[i].automatic };
            }
            _roadSign.Value = vm;
        }
    }
}
