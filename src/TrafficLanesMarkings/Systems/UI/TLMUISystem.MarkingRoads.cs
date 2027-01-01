using System;
using System.Collections.Generic;
using Game.Common;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.InputSystem;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    // The marking panel for a selected road: the game's lines along it, each left as the game
    // paints it, hidden or in another style, and the whole-road switch. Shift applies a choice
    // along the stretch between the two nearest junctions. Lines without a setting follow the
    // default for the road type (RoadTypeLineSystem), which is made from this road's lines here.
    public partial class TLMUISystem
    {
        // Choices the panel sends for a road line besides a MarkingStyle value.
        private const int kRoadLineGame = -1;
        private const int kRoadLineHidden = -2;
        private const int kRoadLineType = -3;

        // The selected road's lines, refreshed every frame the road is selected; rows of the
        // panel, its commands and the overlay all index this list.
        private readonly List<MarkingRoadLine> _roadRows = new List<MarkingRoadLine>();
        private readonly List<MarkingRoadLine> _roadRowsBefore = new List<MarkingRoadLine>();
        private readonly List<float> _roadBoundaryScratch = new List<float>();
        private readonly List<RoadTypeDefault> _typeLineScratch = new List<RoadTypeDefault>();
        private Entity _roadRowsEdge;

        private int _uiHoveredRoadLine = -1;

        /// <summary>Lateral position of the road line row hovered in the panel, for the overlay.</summary>
        public bool TryGetHoveredRoadLine(out Entity edge, out float lateralM)
        {
            edge = _roadRowsEdge;
            lateralM = 0f;
            if (edge == Entity.Null || _uiHoveredRoadLine < 0 || _uiHoveredRoadLine >= _roadRows.Count) return false;
            lateralM = _roadRows[_uiHoveredRoadLine].lateralM;
            return true;
        }

        private void CreateMarkingRoadBindings()
        {
            CreateTrigger<int, int>("SetRoadLine", OnSetRoadLine);
            CreateTrigger<int, string>("SetRoadLineLook", OnSetRoadLineLook);
            CreateTrigger<int>("SetHoveredRoadLine", OnSetHoveredRoadLine);
            CreateTrigger("MakeRoadTypeDefault", OnMakeRoadTypeDefault);
            CreateTrigger("ClearRoadTypeDefault", OnClearRoadTypeDefault);
        }

        private void RefreshRoadRows(Entity edge)
        {
            _roadRowsBefore.Clear();
            if (edge != _roadRowsEdge)
            {
                _roadRows.Clear();
                _roadRowsEdge = edge;
                _uiHoveredRoadLine = -1;
            }
            if (edge == Entity.Null || !EntityManager.Exists(edge))
            {
                _roadRows.Clear();
                return;
            }
            _roadRowsBefore.AddRange(_roadRows);
            MarkingEdgeLineExtractor.CollectRows(EntityManager, edge, _roadRows, _roadBoundaryScratch);
            KeepRowsUntilPainted(edge);
        }

        /// <summary>A hidden line whose setting or default was just taken away has nothing that
        /// lists it until the road is painted again. It keeps its row until then, so rows do not
        /// go and come back.</summary>
        private void KeepRowsUntilPainted(Entity edge)
        {
            if (_roadRowsBefore.Count == 0) return;
            if (!EntityManager.HasComponent<Updated>(edge) && !RoadTypeLineSystem.IsRepaintPending(RoadType(edge))) return;
            bool added = false;
            for (int i = 0; i < _roadRowsBefore.Count; i++)
            {
                float lateral = _roadRowsBefore[i].lateralM;
                if (MarkingEdgeLineExtractor.FindRow(_roadRows, lateral) >= 0) continue;
                bool exists = false;
                for (int b = 0; b < _roadBoundaryScratch.Count && !exists; b++)
                    exists = math.abs(_roadBoundaryScratch[b] - lateral) < MarkingEdgeLine.kMatchM;
                if (!exists) continue;
                _roadRows.Add(new MarkingRoadLine { lateralM = lateral, saved = -1 });
                added = true;
            }
            if (added) _roadRows.Sort((a, b) => a.lateralM.CompareTo(b.lateralM));
        }

        private Entity RoadType(Entity edge)
            => EntityManager.HasComponent<PrefabRef>(edge) ? EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab : Entity.Null;

        private int RoadChoice(Entity edge, MarkingRoadLine row)
        {
            int unset = row.typeDefault ? kRoadLineType : kRoadLineGame;
            if (row.saved < 0 || !EntityManager.HasBuffer<MarkingEdgeLine>(edge)) return unset;
            var lines = EntityManager.GetBuffer<MarkingEdgeLine>(edge, isReadOnly: true);
            if (row.saved >= lines.Length) return unset;
            return ChoiceOf(lines[row.saved].mode, lines[row.saved].style);
        }

        private static int ChoiceOf(MarkingEdgeLineMode mode, int style) => mode switch
        {
            MarkingEdgeLineMode.Hidden => kRoadLineHidden,
            MarkingEdgeLineMode.Restyled => style,
            // MarkingEdgeLineMode.Game, and a mode this version does not know.
            _ => kRoadLineGame,
        };

        /// <summary>The colour, width and settings that go with <see cref="RoadChoice"/>; the default
        /// look where that is no style.</summary>
        private MarkingLineLook RoadLook(Entity edge, MarkingRoadLine row)
        {
            if (RoadChoice(edge, row) < 0) return default;
            return EntityManager.GetBuffer<MarkingEdgeLine>(edge, isReadOnly: true)[row.saved].look;
        }

        /// <summary>The same for <see cref="TypeChoice"/>.</summary>
        private MarkingLineLook TypeLook(Entity edge, MarkingRoadLine row)
            => MarkingEdgeLines.TryGetTypeDefault(EntityManager, edge, row.lateralM, out var line) && line.mode == MarkingEdgeLineMode.Restyled ? line.look : default;

        /// <summary>What the road type's default makes of the line; the game's own without one.</summary>
        private int TypeChoice(Entity edge, MarkingRoadLine row)
            => MarkingEdgeLines.TryGetTypeDefault(EntityManager, edge, row.lateralM, out var line) ? ChoiceOf(line.mode, line.style) : kRoadLineGame;

        /// <summary>The road has line settings of its own, and they show: with all of the game's
        /// markings hidden, what the lines look like is not what the settings say.</summary>
        private bool CanMakeTypeDefault(Entity edge)
            => EntityManager.HasBuffer<MarkingEdgeLine>(edge) && !MarkingEdgeLines.IsHiddenWhole(EntityManager, edge);

        /// <summary>The road type's name as the game shows it, or "" when the game has no text
        /// for it (it then returns the text's id) or the road has a name of its own.</summary>
        private string RoadTypeName(Entity edge)
        {
            if (_nameSystem.TryGetCustomName(edge, out _)) return "";
            string name = _nameSystem.GetRenderedLabelName(edge);
            return string.IsNullOrEmpty(name) || name.StartsWith("Assets.", StringComparison.Ordinal) ? "" : name;
        }

        private void HashRoad(ref Fnv1a h, Entity edge)
        {
            h.Add(edge != Entity.Null ? edge.Index : -1);
            if (edge == Entity.Null) return;
            h.Add(MarkingEdgeLines.IsHiddenWhole(EntityManager, edge));
            h.Add(CanMakeTypeDefault(edge));
            h.Add(RoadTypeLineSystem.Version);
            h.Add(RoadType(edge));
            h.Add(_roadRows.Count);
            for (int i = 0; i < _roadRows.Count; i++)
            {
                h.Add(_roadRows[i].lateralM);
                h.Add(_roadRows[i].painted);
                h.Add(RoadChoice(edge, _roadRows[i]));
                h.Add(_roadRows[i].typeDefault);
                h.Add(TypeChoice(edge, _roadRows[i]));
                h.Add(RoadLook(edge, _roadRows[i]).GetHashCode());
                h.Add(TypeLook(edge, _roadRows[i]).GetHashCode());
            }
            h.Add(_tool.StretchApplied);
            h.Add(_tool.StretchSkipped);
            h.Add(_tool.StretchTick);
        }

        private void FillRoad(PanelStateVM vm, Entity edge)
        {
            vm.selectedEdgeIndex = edge != Entity.Null ? edge.Index : -1;
            if (edge == Entity.Null) return;
            vm.vanillaHidden = MarkingEdgeLines.IsHiddenWhole(EntityManager, edge);
            RoadTypeLineSystem.GetLayers(RoadType(edge), out vm.typeDefaultCity, out vm.typeDefaultPack);
            vm.canMakeTypeDefault = CanMakeTypeDefault(edge);
            vm.roadTypeName = RoadTypeName(edge);
            vm.roadLines = new RoadLineVM[_roadRows.Count];
            for (int i = 0; i < _roadRows.Count; i++)
            {
                vm.roadLines[i] = new RoadLineVM
                {
                    rowIndex = i,
                    choice = RoadChoice(edge, _roadRows[i]),
                    hasTypeDefault = _roadRows[i].typeDefault,
                    typeChoice = TypeChoice(edge, _roadRows[i]),
                    look = LineLooks.ToText(RoadLook(edge, _roadRows[i])),
                    typeLook = LineLooks.ToText(TypeLook(edge, _roadRows[i])),
                    painted = _roadRows[i].painted,
                };
            }
            vm.stretchApplied = _tool.StretchApplied;
            vm.stretchSkipped = _tool.StretchSkipped;
            vm.stretchTick = _tool.StretchTick;
        }

        private static bool ShiftHeld => Keyboard.current != null && Keyboard.current.shiftKey.isPressed;

        /// <summary>One road line: <paramref name="choice"/> is -1 (the game's own), -2
        /// (hidden), -3 (the road type's default) or a MarkingStyle value.
        /// With Shift, the same line along the stretch.</summary>
        private void OnSetRoadLine(int rowIndex, int choice)
        {
            // Another style keeps the look the line had, as a drawn line does.
            MarkingLineLook look = default;
            Entity road = _tool.SelectedEdge;
            if (choice >= 0 && road != Entity.Null && rowIndex >= 0 && rowIndex < _roadRows.Count) look = RoadLook(road, _roadRows[rowIndex]);
            SetRoadLine(rowIndex, choice, look);
        }

        /// <summary>The colour, width and settings of a road line that is painted in a style. With
        /// Shift, the same line along the stretch gets the style and the look.</summary>
        private void OnSetRoadLineLook(int rowIndex, string text)
        {
            Entity edge = _tool.SelectedEdge;
            if (edge == Entity.Null || rowIndex < 0 || rowIndex >= _roadRows.Count) return;
            int style = RoadChoice(edge, _roadRows[rowIndex]);
            if (style < 0 || !TryReadLook("SetRoadLineLook", text, out var look, style)) return;
            SetRoadLine(rowIndex, style, look);
        }

        private void SetRoadLine(int rowIndex, int choice, MarkingLineLook look)
        {
            Entity edge = _tool.SelectedEdge;
            if (edge == Entity.Null || rowIndex < 0 || rowIndex >= _roadRows.Count)
            {
                log.Warn($"SetRoadLine ignored — no road selected or row {rowIndex} out of range");
                return;
            }
            float lateral = _roadRows[rowIndex].lateralM;

            if (ShiftHeld)
            {
                ApplyAlongStretch(edge, (target, sameWay) =>
                {
                    float x = sameWay ? lateral : -lateral;
                    if (!MarkingEdgeLines.HasBoundary(EntityManager, target, x)) return false;
                    SetRoadLine(target, x, choice, look);
                    return true;
                });
            }
            else
            {
                SetRoadLine(edge, lateral, choice, look);
            }
            log.Debug($"UI: road #{edge.Index} line at {lateral:0.00} m → {(choice == kRoadLineType ? "road type default" : choice == kRoadLineHidden ? "hidden" : choice >= 0 ? ((MarkingStyle)choice).ToString() : "game's own")}{(ShiftHeld ? " along the stretch" : "")}");
        }

        /// <summary>The road type's default takes the road's setting away; the game's own holds
        /// also where the road type has a default for the line.</summary>
        private void SetRoadLine(Entity edge, float lateralM, int choice, MarkingLineLook look)
        {
            if (choice == kRoadLineType) MarkingEdgeLines.Set(EntityManager, edge, lateralM, null, 0);
            else if (choice == kRoadLineHidden) MarkingEdgeLines.Set(EntityManager, edge, lateralM, MarkingEdgeLineMode.Hidden, 0);
            else if (choice >= 0) MarkingEdgeLines.Set(EntityManager, edge, lateralM, MarkingEdgeLineMode.Restyled, choice, look);
            else MarkingEdgeLines.SetGame(EntityManager, edge, lateralM);
        }

        /// <summary>Makes what the lines of the selected road look like now the city's default
        /// for its type. The road's own line settings then go: it follows the default and looks
        /// the same. Lines the type has a city default for and this road does not have (another
        /// lane layout) keep theirs (RoadTypeLineSystem.SetCityDefault).</summary>
        private void OnMakeRoadTypeDefault()
        {
            Entity edge = _tool.SelectedEdge;
            if (edge == Entity.Null || !EntityManager.Exists(edge) || !CanMakeTypeDefault(edge))
            {
                log.Warn("MakeRoadTypeDefault ignored — no road selected, or it has no line settings that show");
                return;
            }
            RefreshRoadRows(edge);
            _typeLineScratch.Clear();
            var looks = new (int choice, MarkingLineLook look)[_roadRows.Count];
            for (int i = 0; i < looks.Length; i++)
            {
                float lateral = _roadRows[i].lateralM;
                int choice = RoadChoice(edge, _roadRows[i]);
                MarkingLineLook look = RoadLook(edge, _roadRows[i]);
                if (choice == kRoadLineType)
                {
                    choice = TypeChoice(edge, _roadRows[i]);
                    look = TypeLook(edge, _roadRows[i]);
                }
                looks[i] = (choice, look);
                // Left out, a line is the game's own, unless a pack's default would come back.
                if (choice == kRoadLineGame && !RoadTypeLineSystem.PackHasDefault(edge, lateral)) continue;
                _typeLineScratch.Add(new RoadTypeDefault
                {
                    lateralM = lateral,
                    mode = choice == kRoadLineHidden ? MarkingEdgeLineMode.Hidden : choice >= 0 ? MarkingEdgeLineMode.Restyled : MarkingEdgeLineMode.Game,
                    style = Math.Max(choice, 0),
                    look = look,
                });
            }
            RoadTypeLineSystem.SetCityDefault(edge, _typeLineScratch);

            // SetCityDefault is also false when the city had this default already, so what
            // counts is whether the type gives the road the same lines now.
            for (int i = 0; i < looks.Length; i++)
            {
                if (TypeChoice(edge, _roadRows[i]) == looks[i].choice && TypeLook(edge, _roadRows[i]).Equals(looks[i].look)) continue;
                log.Warn($"MakeRoadTypeDefault: the default for the type of road #{edge.Index} was not taken over; the road keeps its own settings");
                return;
            }
            MarkingEdgeLines.ClearLines(EntityManager, edge);
            log.Debug($"UI: lines of road #{edge.Index} → city default for its road type");
        }

        /// <summary>Takes the city's default for the selected road's type away; a pack's counts
        /// again. Roads with settings of their own keep them.</summary>
        private void OnClearRoadTypeDefault()
        {
            Entity edge = _tool.SelectedEdge;
            if (edge == Entity.Null || !EntityManager.Exists(edge))
            {
                log.Warn("ClearRoadTypeDefault ignored — no road selected");
                return;
            }
            bool cleared = RoadTypeLineSystem.ClearCityDefault(RoadType(edge));
            log.Debug($"UI: city default for the type of road #{edge.Index} {(cleared ? "cleared" : "was not set")}");
        }

        /// <summary>The whole-road switch, the road's counterpart of the junction's "vanilla
        /// markings". With Shift, the stretch takes the selected road's new state.</summary>
        private void ToggleRoadVanillaMarkings(Entity edge)
        {
            bool hide = !MarkingEdgeLines.IsHiddenWhole(EntityManager, edge);
            if (ShiftHeld)
                ApplyAlongStretch(edge, (target, sameWay) => { MarkingEdgeLines.SetHiddenWhole(EntityManager, target, hide); return true; });
            else
                MarkingEdgeLines.SetHiddenWhole(EntityManager, edge, hide);
            log.Debug($"UI: vanilla markings on road #{edge.Index} → {(hide ? "hidden" : "shown")}{(ShiftHeld ? " along the stretch" : "")}");
        }

        /// <summary>Runs <paramref name="apply"/> on the selected road and on every road of its
        /// stretch whose lanes match (MarkingEdgeLines.ForEachInStretch); the counts go to the
        /// panel, the selected road included in the changed ones.</summary>
        private void ApplyAlongStretch(Entity edge, Func<Entity, bool, bool> apply)
        {
            bool self = apply(edge, true);
            MarkingEdgeLines.ForEachInStretch(EntityManager, edge, apply, out int applied, out int skipped);
            _tool.ReportStretch(applied + (self ? 1 : 0), skipped);
            log.Debug($"UI: road #{edge.Index} along the stretch: {applied} other road(s) changed, {skipped} skipped");
        }

        private void OnSetHoveredRoadLine(int rowIndex)
        {
            _uiHoveredRoadLine = rowIndex;
        }
    }
}
