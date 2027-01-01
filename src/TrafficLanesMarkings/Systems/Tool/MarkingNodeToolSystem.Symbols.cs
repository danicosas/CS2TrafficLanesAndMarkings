using Game.Input;
using Game.Net;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Symbols and texts on the lanes (MarkingSymbol): the player picks one in the panel and clicks a
    // lane of the selected road, or of a road at the selected junction. The panel's fields and lists
    // call the entry points here (TLMUISystem.MarkingSymbols.cs).
    public partial class MarkingNodeToolSystem
    {
        // Message keys; each needs an entry in MESSAGES in the UI's mods/toolbar.tsx.
        public const string kMessageSymbolNoText = "markings.symbol.noText";
        public const string kMessageSymbolNoNumber = "markings.symbol.noNumber";
        public const string kMessageSymbolNoLane = "markings.symbol.noLane";
        public const string kMessageSymbolNoRoom = "markings.symbol.noRoom";

        // The cursor counts as being on a road this far above or below it, in metres, and not on the
        // one that crosses over it.
        private const float kSymbolHeightM = 3f;

        private ProxyAction _symbolModeAction;

        // What the next click places. Kept when the tool is closed and reopened within a session,
        // like the line style.
        private RoadSymbolKind _symbolKind = RoadSymbolKind.Number;
        private RoadSymbolColour _symbolColour = RoadSymbolColour.White;
        private string _symbolNumber = "50";
        private string _symbolText = "";

        // Under the cursor: a symbol that is there already, or -1, and the one a click would place.
        private int _hoveredSymbol = -1;
        private bool _hasSymbolPreview;
        private MarkingSymbol _symbolPreview;

        // The symbol clicked last, whose row the panel opens; the tick counts the clicks.
        private int _lastClickedSymbol = -1;
        private int _lastSymbolTick;

        public RoadSymbolKind SymbolKind => _symbolKind;
        public RoadSymbolColour SymbolColour => _symbolColour;
        /// <summary>The text field that goes with the picked kind; empty for a kind without
        /// one.</summary>
        public string SymbolText => _symbolKind == RoadSymbolKind.Number ? _symbolNumber : _symbolKind == RoadSymbolKind.Text ? _symbolText : "";
        public int HoveredSymbol => _hoveredSymbol;
        public int LastClickedSymbol => _lastClickedSymbol;
        public int LastSymbolTick => _lastSymbolTick;

        /// <summary>The symbol a click would place now.</summary>
        public bool TryGetSymbolPreview(out MarkingSymbol symbol)
        {
            symbol = _symbolPreview;
            return _hasSymbolPreview && _hoveredSymbol < 0;
        }

        /// <summary>Panel "Symbols" button and hotkey: into symbol mode, or back to lines. Drops a
        /// half-picked line and a fill being drawn.</summary>
        public void ToggleSymbolMode()
        {
            if (_state == MarkingToolState.PlacingSymbol)
            {
                LeaveSymbolMode();
                return;
            }
            DropUnfinished();
            if (_state != MarkingToolState.NodeSelected) return;
            _state = MarkingToolState.PlacingSymbol;
            log.Debug($"symbol: placing on node #{_selectedNode.Index}");
        }

        private void LeaveSymbolMode()
        {
            if (_state != MarkingToolState.PlacingSymbol) return;
            ForgetSymbolHover();
            _state = MarkingToolState.NodeSelected;
            log.Debug("symbol: placing ended");
        }

        private void ForgetSymbolHover()
        {
            _hoveredSymbol = -1;
            _hasSymbolPreview = false;
        }

        public void SetSymbolKind(int kind)
        {
            if (kind >= 0 && kind <= (int)RoadSymbolKind.UTurn) _symbolKind = (RoadSymbolKind)kind;
        }

        public void SetSymbolColour(int colour) => _symbolColour = colour == (int)RoadSymbolColour.Yellow ? RoadSymbolColour.Yellow : RoadSymbolColour.White;

        /// <summary>The text or speed number of the next symbol.</summary>
        public void SetSymbolText(string text)
        {
            string clean = RoadSymbolLayout.CleanText(_symbolKind, text);
            if (_symbolKind == RoadSymbolKind.Number) _symbolNumber = clean;
            else if (_symbolKind == RoadSymbolKind.Text) _symbolText = clean;
        }

        /// <summary>Every frame of the tool: the hotkey, and in symbol mode what is under the
        /// cursor.</summary>
        private void UpdateSymbolInput()
        {
            if (_symbolModeAction != null && _symbolModeAction.WasPerformedThisFrame()) ToggleSymbolMode();
            ForgetSymbolHover();
            if (_state != MarkingToolState.PlacingSymbol || !HitSomething) return;
            _hoveredSymbol = HitTestSymbols(CursorWorldPos);
            _hasSymbolPreview = TryPlaceAt(CursorWorldPos, out _symbolPreview, out _);
        }

        /// <summary>The picked symbol on the lane under the cursor. False when that is no lane of the
        /// selection; <paramref name="fits"/>: the road is long enough for it.</summary>
        private bool TryPlaceAt(float3 cursor, out MarkingSymbol symbol, out bool fits)
        {
            symbol = new MarkingSymbol { kind = _symbolKind, colour = _symbolColour };
            symbol.text.CopyFromTruncated(SymbolText);
            fits = false;
            if (_selectedEdge != Entity.Null)
            {
                if (!TryFindLane(_selectedEdge, cursor, out var here)) return false;
                fits = Fits(here);
                symbol = MarkingSymbolUtils.MovedTo(symbol, _selectedEdge, here, atEnd: here.distanceM > here.road.length * 0.5f);
                return true;
            }
            if (!MarkingClipboardUtils.IsJunction(EntityManager, _selectedNode)) return false;
            var roads = EntityManager.GetBuffer<ConnectedEdge>(_selectedNode, isReadOnly: true);
            for (int i = 0; i < roads.Length; i++)
            {
                Entity edge = roads[i].m_Edge;
                if (!LaneConnectorUtils.EdgeMeetsNode(EntityManager, _selectedNode, edge) || !TryFindLane(edge, cursor, out var place)) continue;
                fits = Fits(place);
                symbol = MarkingSymbolUtils.MovedTo(symbol, edge, place, atEnd: EntityManager.GetComponentData<Edge>(edge).m_End == _selectedNode);
                return true;
            }
            return false;
        }

        private bool TryFindLane(Entity edge, float3 cursor, out SymbolPlace place)
            => MarkingSymbolUtils.TryFindPlace(EntityManager, edge, cursor, _symbolKind, out place) && math.abs(place.At(0f, 0f).y - cursor.y) < kSymbolHeightM;

        private bool Fits(in SymbolPlace place) => RoadSymbolLayout.LengthM(_symbolKind, place.lane.widthM) <= place.road.length;

        /// <summary>The symbol of the selection the cursor is on, or -1.</summary>
        private int HitTestSymbols(float3 cursor)
        {
            if (!EntityManager.HasBuffer<MarkingSymbol>(_selectedNode)) return -1;
            var symbols = EntityManager.GetBuffer<MarkingSymbol>(_selectedNode, isReadOnly: true);
            for (int i = 0; i < symbols.Length; i++)
            {
                if (!MarkingSymbolUtils.TryPlace(EntityManager, symbols[i], out var place)) continue;
                if (!place.road.TryFind(cursor, out float lateral, out float distance)) continue;
                if (math.abs(place.At(0f, 0f).y - cursor.y) >= kSymbolHeightM) continue;
                if (math.abs(lateral - place.lane.lateralM) <= RoadSymbolLayout.WidthM(symbols[i].kind, place.lane.widthM) * 0.5f
                    && math.abs(distance - place.distanceM) <= RoadSymbolLayout.LengthM(symbols[i].kind, place.lane.widthM) * 0.5f) return i;
            }
            return -1;
        }

        /// <summary>A click in symbol mode: opens the row of the symbol under the cursor, or places
        /// the picked one on the lane there.</summary>
        private void ClickSymbol()
        {
            int hit = HitSomething ? HitTestSymbols(CursorWorldPos) : -1;
            if (hit >= 0)
            {
                ShowSymbol(hit);
                return;
            }
            if (!HitSomething || !TryPlaceAt(CursorWorldPos, out var symbol, out bool fits))
            {
                ShowMessage(kMessageSymbolNoLane);
                return;
            }
            if (!CheckText(symbol.kind, SymbolText)) return;
            if (!fits)
            {
                ShowMessage(kMessageSymbolNoRoom);
                return;
            }
            EnsureNodeSettings(_selectedNode);
            var symbols = EntityManager.HasBuffer<MarkingSymbol>(_selectedNode)
                ? EntityManager.GetBuffer<MarkingSymbol>(_selectedNode)
                : EntityManager.AddBuffer<MarkingSymbol>(_selectedNode);
            symbols.Add(symbol);
            ShowSymbol(symbols.Length - 1);
            log.Debug($"symbol: {symbol.kind} '{symbol.text}' placed on road #{symbol.edge.Index}, lane at {symbol.lateralM:0.00} m, {symbol.distanceM:0.0} m from its {(symbol.atEnd ? "end" : "start")}");
        }

        private void ShowSymbol(int index)
        {
            _lastClickedSymbol = index;
            _lastSymbolTick++;
        }

        /// <summary>False, with a message, for a text or number that has not been typed yet.</summary>
        private bool CheckText(RoadSymbolKind kind, string text)
        {
            if (!RoadSymbolLayout.HasText(kind) || text.Length > 0) return true;
            ShowMessage(kind == RoadSymbolKind.Number ? kMessageSymbolNoNumber : kMessageSymbolNoText);
            return false;
        }

        // ---- The panel's rows ----

        private bool TryGetSymbol(int index, out MarkingSymbol symbol)
        {
            symbol = default;
            // The index comes from the panel and can be stale.
            if (_selectedNode == Entity.Null || index < 0 || index >= MarkingSymbolUtils.Count(EntityManager, _selectedNode)) return false;
            symbol = EntityManager.GetBuffer<MarkingSymbol>(_selectedNode, isReadOnly: true)[index];
            return true;
        }

        /// <summary>Stores a changed symbol, moved along its lane where it no longer fits.</summary>
        private void StoreSymbol(int index, MarkingSymbol symbol)
        {
            if (MarkingSymbolUtils.TryPlace(EntityManager, symbol, out var place))
                symbol = MarkingSymbolUtils.MovedTo(symbol, symbol.edge, place, symbol.atEnd);
            var symbols = EntityManager.GetBuffer<MarkingSymbol>(_selectedNode);
            symbols[index] = symbol;
        }

        /// <summary>Makes a placed symbol another one. A text or number keeps what it says where the
        /// new kind can say it, and otherwise takes what is typed for the next one. Without either
        /// it stays what it is, and its row asks for the text (<see cref="ChangeSymbolText"/>).</summary>
        public void ChangeSymbolKind(int index, int kind)
        {
            if (!TryGetSymbol(index, out var symbol) || kind < 0 || kind > (int)RoadSymbolKind.UTurn) return;
            var picked = (RoadSymbolKind)kind;
            string text = RoadSymbolLayout.CleanText(picked, symbol.text.ToString());
            if (text.Length == 0) text = picked == RoadSymbolKind.Number ? _symbolNumber : picked == RoadSymbolKind.Text ? _symbolText : "";
            StoreKindAndText(index, symbol, picked, text);
        }

        /// <summary>The text or number of a placed symbol, which becomes one of that
        /// <paramref name="kind"/> if it is not yet.</summary>
        public void ChangeSymbolText(int index, int kind, string typed)
        {
            if (!TryGetSymbol(index, out var symbol) || !RoadSymbolLayout.HasText((RoadSymbolKind)kind)) return;
            StoreKindAndText(index, symbol, (RoadSymbolKind)kind, RoadSymbolLayout.CleanText((RoadSymbolKind)kind, typed));
        }

        private void StoreKindAndText(int index, MarkingSymbol symbol, RoadSymbolKind kind, string text)
        {
            if (!CheckText(kind, text)) return;
            symbol.kind = kind;
            symbol.text = default;
            symbol.text.CopyFromTruncated(text);
            StoreSymbol(index, symbol);
        }

        public void ChangeSymbolColour(int index, int colour)
        {
            if (!TryGetSymbol(index, out var symbol)) return;
            symbol.colour = colour == (int)RoadSymbolColour.Yellow ? RoadSymbolColour.Yellow : RoadSymbolColour.White;
            StoreSymbol(index, symbol);
        }

        public void ChangeSymbolDistance(int index, float distanceM)
        {
            if (!TryGetSymbol(index, out var symbol)) return;
            symbol.distanceM = math.max(0f, distanceM);
            StoreSymbol(index, symbol);
        }

        public void DeleteSymbol(int index)
        {
            if (!TryGetSymbol(index, out _)) return;
            EntityManager.GetBuffer<MarkingSymbol>(_selectedNode).RemoveAt(index);
            ForgetSymbolHover();
            ShowSymbol(-1);
            log.Debug($"symbol: #{index} deleted on node #{_selectedNode.Index}");
        }
    }
}
