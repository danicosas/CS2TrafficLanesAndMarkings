using System;
using Game.City;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    /// <summary>Mirrored by MarkingSymbolsVM in hooks/useMarkingSymbols.ts. <c>placing</c>: symbol
    /// mode is on. <c>kind</c> (RoadSymbolKind), <c>text</c> and <c>colour</c> (RoadSymbolColour)
    /// of the next symbol. <c>hovered</c>: the one under the cursor in the world, or -1.
    /// <c>clicked</c>: the one clicked or placed last, or -1; <c>clickTick</c> counts
    /// those.</summary>
    public class MarkingSymbolsVM
    {
        public bool placing;
        public int kind;
        public string text = "";
        public int colour;
        public bool leftHandTraffic;
        public int hovered = -1;
        public int clicked = -1;
        public int clickTick;
        public MarkingSymbolVM[] symbols = Array.Empty<MarkingSymbolVM>();
    }

    /// <summary><c>distance</c>: metres from the junction, on a road from its nearer end when it
    /// was placed, to the middle of the symbol; <c>maxDistance</c>: the length of its
    /// road.</summary>
    public class MarkingSymbolVM
    {
        public int kind;
        public string text = "";
        public int colour;
        public float distance;
        public float maxDistance;
    }

    // The marking panel's symbols and texts: what the next click on a lane places, and the list of
    // those on the selected junction or road. What the buttons do is in MarkingNodeToolSystem.Symbols.cs.
    public partial class TLMUISystem
    {
        private ValueBindingHelper<MarkingSymbolsVM> _markingSymbols;
        private ulong _lastSymbolsHash;
        private CityConfigurationSystem _symbolCityConfig;

        // Symbol row hovered in the panel (-1 = none); MarkingOverlaySystem frames that symbol.
        private int _uiHoveredSymbol = -1;
        public int UIHoveredSymbolIndex => _uiHoveredSymbol;

        private void CreateMarkingSymbolBindings()
        {
            _symbolCityConfig = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            _markingSymbols = CreateBinding("GetMarkingSymbols", new MarkingSymbolsVM());
            CreateTrigger("ToggleSymbolMode", () => _tool.ToggleSymbolMode());
            CreateTrigger<int>("SetSymbolKind", kind => _tool.SetSymbolKind(kind));
            CreateTrigger<string>("SetSymbolText", text => _tool.SetSymbolText(text));
            CreateTrigger<int>("SetSymbolColour", colour => _tool.SetSymbolColour(colour));
            CreateTrigger<int, int>("ChangeSymbolKind", (index, kind) => _tool.ChangeSymbolKind(index, kind));
            CreateTrigger<int, int, string>("ChangeSymbolText", (index, kind, text) => _tool.ChangeSymbolText(index, kind, text));
            CreateTrigger<int, int>("ChangeSymbolColour", (index, colour) => _tool.ChangeSymbolColour(index, colour));
            // Centimetres.
            CreateTrigger<int, int>("ChangeSymbolDistance", (index, distance) => _tool.ChangeSymbolDistance(index, distance / 100f));
            CreateTrigger<int>("DeleteSymbol", index =>
            {
                _tool.DeleteSymbol(index);
                ClearUIHover();
            });
            CreateTrigger<int>("SetHoveredSymbol", index => _uiHoveredSymbol = index);
        }

        private void RefreshMarkingSymbols(bool isActive, Entity owner)
        {
            var h = Fnv1a.Create();
            h.Add(isActive);
            if (isActive)
            {
                h.Add(owner);
                h.Add(_tool.ToolState == MarkingToolState.PlacingSymbol);
                h.Add((int)_tool.SymbolKind);
                h.Add((int)_tool.SymbolColour);
                HashText(ref h, _tool.SymbolText);
                h.Add(_tool.HoveredSymbol);
                h.Add(_tool.LastClickedSymbol);
                h.Add(_tool.LastSymbolTick);
                if (owner != Entity.Null) MarkingClipboardUtils.HashSymbols(EntityManager, owner, ref h);
            }
            if (h.Value == _lastSymbolsHash) return;
            _lastSymbolsHash = h.Value;

            var vm = new MarkingSymbolsVM();
            if (isActive)
            {
                vm.placing = _tool.ToolState == MarkingToolState.PlacingSymbol;
                vm.kind = (int)_tool.SymbolKind;
                vm.text = _tool.SymbolText;
                vm.colour = (int)_tool.SymbolColour;
                vm.leftHandTraffic = _symbolCityConfig.leftHandTraffic;
                vm.hovered = _tool.HoveredSymbol;
                vm.clicked = _tool.LastClickedSymbol;
                vm.clickTick = _tool.LastSymbolTick;
                vm.symbols = new MarkingSymbolVM[owner != Entity.Null ? MarkingSymbolUtils.Count(EntityManager, owner) : 0];
                for (int i = 0; i < vm.symbols.Length; i++) vm.symbols[i] = Describe(EntityManager.GetBuffer<MarkingSymbol>(owner, isReadOnly: true)[i]);
            }
            _markingSymbols.Value = vm;
        }

        private MarkingSymbolVM Describe(in MarkingSymbol symbol) => new MarkingSymbolVM
        {
            kind = (int)symbol.kind,
            text = symbol.text.ToString(),
            colour = (int)symbol.colour,
            distance = symbol.distanceM,
            maxDistance = MarkingSymbolUtils.TryPlace(EntityManager, symbol, out var place) ? math.floor(place.road.length) : symbol.distanceM,
        };
    }
}
