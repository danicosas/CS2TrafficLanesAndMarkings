using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    /// <summary>The Road Dressing window; mirrored by RoadDressingVM in hooks/useRoadDressing.ts.
    /// <c>kind</c>: the page that is open, a RoadDressingKind. <c>reset</c>: a click gives a road back
    /// what its type has, of what the page is about. Streetlights: <c>side</c>, a StreetlightSide;
    /// <c>spacing</c>, metres; <c>model</c>, an id of the list GetStreetlightModels, or -1 for the
    /// model of the road type. Edging: <c>sides</c>, RoadSides; <c>edging</c>, an EdgingChoice;
    /// <c>edgingModel</c>, an id of the list GetEdgingModels or -1 for none. Wires: what a click
    /// hides. Pillars: whether one is selected, whether it is held where it stands, how far it was
    /// moved and can be moved, in metres, and its model, an id of the list GetPillarModels or -1 for
    /// the one the game chose.</summary>
    public class RoadDressingVM
    {
        public bool active;
        public int kind = (int)RoadDressingKind.Streetlights;
        public bool reset;
        public int side;
        public int spacing;
        public int model = -1;
        public int sides;
        public int edging;
        public int edgingModel = -1;
        public bool hideWires;
        public bool hidePoles;
        public bool pillar;
        public bool pillarHeld;
        public float along;
        public float alongMin;
        public float alongMax;
        public float across;
        public float acrossMin;
        public float acrossMax;
        public int pillarModel = -1;
    }

    // The Road Dressing window (mods/road-dressing-panel.tsx): what the next click does to a road or
    // to the selected pillar, the models to pick from, and where the player dragged the window. The
    // choices live in RoadDressingToolSystem; the window position is kept in the settings like the
    // Speed Limits window's.
    public partial class TLMUISystem
    {
        /// <summary>A list of models in the window: what was last sent, to find a picked one
        /// again.</summary>
        private sealed class ModelList
        {
            private readonly ValueBindingHelper<RoadTypeVM[]> _binding;
            private List<RoadTypeChoice> _choices = new List<RoadTypeChoice>();

            public ModelList(ValueBindingHelper<RoadTypeVM[]> binding) => _binding = binding;

            public void Fill(List<RoadTypeChoice> choices)
            {
                _choices = choices;
                var vms = new RoadTypeVM[choices.Count];
                for (int i = 0; i < vms.Length; i++)
                    vms[i] = new RoadTypeVM { id = choices[i].prefab.Index, name = choices[i].name, icon = choices[i].icon };
                _binding.Value = vms;
            }

            public bool Has(Entity model) => _choices.Exists(choice => choice.prefab == model);

            /// <summary>The model with that id. Entity.Null for an id that is not in the list, such
            /// as -1 for the first row of the list, which stands for no model.</summary>
            public Entity Find(int id)
            {
                for (int i = 0; i < _choices.Count; i++)
                    if (_choices[i].prefab.Index == id) return _choices[i].prefab;
                return Entity.Null;
            }
        }

        private ValueBindingHelper<RoadDressingVM> _roadDressing;
        private ValueBindingHelper<ToolboxLayoutVM> _roadDressingLayout;
        private RoadDressingToolSystem _dressingTool;
        private ModelList _streetlights;
        private ModelList _edgings;
        private ModelList _pillarModels;
        // The page the lists were last read for, and for the pillars the part that was selected.
        private RoadDressingKind _listedKind;
        private PillarPart _listedPart;
        private ulong _lastRoadDressingHash;

        private void CreateRoadDressingBindings()
        {
            _dressingTool = World.GetOrCreateSystemManaged<RoadDressingToolSystem>();
            _roadDressing = CreateBinding("GetRoadDressing", new RoadDressingVM());
            _roadDressingLayout = CreateBinding("GetRoadDressingLayout", ParseSpeedPaletteLayout(Mod.Settings?.RoadDressingLayout));
            _streetlights = new ModelList(CreateBinding("GetStreetlightModels", Array.Empty<RoadTypeVM>()));
            _edgings = new ModelList(CreateBinding("GetEdgingModels", Array.Empty<RoadTypeVM>()));
            _pillarModels = new ModelList(CreateBinding("GetPillarModels", Array.Empty<RoadTypeVM>()));
            CreateTrigger<int>("SetRoadDressingKind", kind => _dressingTool.SetKind(kind));
            CreateTrigger<int>("SetStreetlightSide", side => _dressingTool.SetSide(side));
            CreateTrigger<int>("SetStreetlightSpacing", metres => _dressingTool.SetSpacing(metres));
            CreateTrigger<int>("SetStreetlightModel", id => _dressingTool.SetModel(_streetlights.Find(id)));
            CreateTrigger<int>("SetEdgingSides", sides => _dressingTool.SetEdgingSides(sides));
            CreateTrigger<int>("SetEdgingPick", pick => _dressingTool.SetEdgingPick(pick));
            CreateTrigger<int>("SetEdgingModel", id => _dressingTool.SetEdgingModel(_edgings.Find(id)));
            CreateTrigger<bool, bool>("SetHiddenWires", (wires, poles) => _dressingTool.SetHiddenParts(wires, poles));
            CreateTrigger<int>("SetPillarModel", id => _dressingTool.RequestPillar(PillarAction.Model, model: _pillarModels.Find(id)));
            // Centimetres: the value goes over as a whole number.
            CreateTrigger<int>("SetPillarAlong", centimetres => _dressingTool.RequestPillar(PillarAction.Along, centimetres * 0.01f));
            CreateTrigger<int>("SetPillarAcross", centimetres => _dressingTool.RequestPillar(PillarAction.Across, centimetres * 0.01f));
            CreateTrigger("RemovePillar", () => _dressingTool.RequestPillar(PillarAction.Remove));
            CreateTrigger("ResetPillar", () => _dressingTool.RequestPillar(PillarAction.Reset));
            CreateTrigger<bool>("SetRoadDressingReset", reset => _dressingTool.SetReset(reset));
            // Sent once when a drag of the window ends.
            CreateTrigger<int, int>("SetRoadDressingLayout", OnSetRoadDressingLayout);
            CreateRoadSignBindings();
        }

        private void OnSetRoadDressingLayout(int x, int y)
        {
            var vm = new ToolboxLayoutVM { x = Math.Max(0, x), y = Math.Max(0, y) };
            if (Mod.Settings != null)
            {
                Mod.Settings.RoadDressingLayout = PlaceText(vm);
                Mod.Settings.Apply();
            }
            _roadDressingLayout.Value = vm;
        }

        private void RefreshRoadDressing()
        {
            bool active = _dressingTool.IsActive;
            RefreshDressingModels(active);
            RefreshRoadSign();

            var vm = new RoadDressingVM { active = active };
            if (active)
            {
                vm.kind = (int)_dressingTool.Kind;
                vm.reset = _dressingTool.ResetPicked;
                vm.side = (int)_dressingTool.Side;
                vm.spacing = _dressingTool.Spacing;
                vm.model = IdOf(_dressingTool.Model);
                vm.sides = (int)_dressingTool.EdgingSides;
                vm.edging = (int)_dressingTool.EdgingPick;
                vm.edgingModel = IdOf(_dressingTool.EdgingModel);
                vm.hideWires = (_dressingTool.HiddenParts & OverheadParts.Wires) != 0;
                vm.hidePoles = (_dressingTool.HiddenParts & OverheadParts.Poles) != 0;
                if (_dressingTool.HasPillar) FillPillar(vm);
            }
            var h = Fnv1a.Create();
            h.Add(vm.active);
            h.Add(vm.kind);
            h.Add(vm.reset);
            h.Add(vm.side);
            h.Add(vm.spacing);
            h.Add(vm.model);
            h.Add(vm.sides);
            h.Add(vm.edging);
            h.Add(vm.edgingModel);
            h.Add(vm.hideWires);
            h.Add(vm.hidePoles);
            h.Add(vm.pillar);
            h.Add(vm.pillarHeld);
            h.Add(vm.along);
            h.Add(vm.alongMin);
            h.Add(vm.alongMax);
            h.Add(vm.across);
            h.Add(vm.acrossMin);
            h.Add(vm.acrossMax);
            h.Add(vm.pillarModel);
            if (h.Value == _lastRoadDressingHash) return;
            _lastRoadDressingHash = h.Value;
            _roadDressing.Value = vm;
        }

        private void FillPillar(RoadDressingVM vm)
        {
            Bounds1 along = _dressingTool.PillarAlong, across = _dressingTool.PillarSideways;
            vm.pillar = true;
            vm.pillarHeld = _dressingTool.IsPillarHeld;
            vm.along = _dressingTool.PillarNudge.y;
            vm.alongMin = along.min;
            vm.alongMax = along.max;
            vm.across = _dressingTool.PillarNudge.x;
            vm.acrossMin = across.min;
            vm.acrossMax = across.max;
            vm.pillarModel = IdOf(_dressingTool.PillarModel);
        }

        private static int IdOf(Entity model) => model == Entity.Null ? -1 : model.Index;

        /// <summary>Reads the models of a page anew each time it opens: asset packs add some. A
        /// picked one that is gone is not picked any more.</summary>
        private void RefreshDressingModels(bool active)
        {
            RoadDressingKind kind = active ? _dressingTool.Kind : 0;
            PillarPart part = active && _dressingTool.HasPillar ? _dressingTool.SelectedPart : PillarPart.None;
            if (kind == _listedKind && (part == PillarPart.None || part == _listedPart)) return;
            _listedKind = kind;
            _listedPart = part;
            if (kind == RoadDressingKind.Streetlights)
            {
                _streetlights.Fill(_dressingTool.Models.Collect());
                if (_dressingTool.Model != Entity.Null && !_streetlights.Has(_dressingTool.Model)) _dressingTool.SetModel(Entity.Null);
            }
            else if (kind == RoadDressingKind.Edging)
            {
                _edgings.Fill(_dressingTool.EdgingModels.Collect());
                if (_dressingTool.EdgingModel != Entity.Null && !_edgings.Has(_dressingTool.EdgingModel)) _dressingTool.SetEdgingModel(Entity.Null);
            }
            else if (part != PillarPart.None) _pillarModels.Fill(_dressingTool.PillarModels.Collect(part));
        }
    }
}
