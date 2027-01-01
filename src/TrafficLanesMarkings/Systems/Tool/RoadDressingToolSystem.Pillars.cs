using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Dressing;
using TrafficLanesMarkings.Utilities;
using Edge = Game.Net.Edge;
using Node = Game.Net.Node;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>What the window does with the selected pillar.</summary>
    public enum PillarAction
    {
        /// <summary>Another model; none for the one the game chose.</summary>
        Model,
        /// <summary>Metres along the road.</summary>
        Along,
        /// <summary>Metres to the right.</summary>
        Across,
        Remove,
        /// <summary>Back as the game has it.</summary>
        Reset,
    }

    // The page for bridge pillars. A click selects the pillar under the cursor; the window then moves
    // it along or across the deck, gives it another model, or removes it, each at once. A pillar is
    // one object: a column, the beam across two columns, or the foot below one. Along the deck the
    // parts of one support go together, because a beam has to stay on its columns; everything else is
    // for the one part.
    //
    // The changes are BridgePillars entries on the road or node the pillar belongs to, and
    // DressedPillarSystem carries them out. The selection is kept by the place the game gives the
    // pillar, because the pillar itself is replaced by a change of model.
    public partial class RoadDressingToolSystem
    {
        public const string kHintPillars = "roadDressing.pillars";
        public const string kHintPillarSelected = "roadDressing.pillars.selected";
        public const string kHintPillarsReset = "roadDressing.pillars.reset";
        public const string kMsgNoPillar = "roadDressing.pillars.none";
        public const string kMsgPillarFixed = "roadDressing.pillars.fixed";
        public const string kMsgPillarOwned = "roadDressing.pillars.owned";

        private DressedPillarSystem _pillarSystem;
        private EntityQuery _pillarQuery;

        // The pillar under the cursor, and what it belongs to.
        private Entity _pointed;
        private Entity _pointedOwner;

        // The selected one: what it belongs to, and its entry as it is now.
        private Entity _pillarOwner;
        private Entity _pillar;
        private RoadDressing _pillarEntry;
        private BridgeDeck _deck;
        private bool _hasDeck;

        // From the window; carried out in the next update of the tool, before the game builds.
        private readonly List<(PillarAction action, float metres, Entity model)> _pillarRequests = new List<(PillarAction, float, Entity)>();

        // Where changed pillars stand near the camera, and where removed ones stood.
        private readonly List<float3> _changedPillars = new List<float3>();
        private readonly List<(float distanceSq, float3 position)> _nearPillars = new List<(float, float3)>();
        private readonly List<Entity> _support = new List<Entity>();
        private readonly HashSet<Entity> _owners = new HashSet<Entity>();

        /// <summary>A pillar is selected.</summary>
        public bool HasPillar => _pillarOwner != Entity.Null;

        /// <summary>What it is of its support, which decides the models it can have.</summary>
        public PillarPart SelectedPart => _pillarEntry.part;

        /// <summary>Its model; Entity.Null for the one the game chose.</summary>
        public Entity PillarModel => _pillarEntry.HasModel ? _pillarSystem.Models.Find(_pillarEntry) : Entity.Null;

        /// <summary>It stands on a road below, which decides where.</summary>
        public bool IsPillarHeld => HasPillar && (!_hasDeck || BridgePillars.IsAttached(EntityManager, _pillar));

        /// <summary>Metres to the right and forward from where the game puts it.</summary>
        public float2 PillarNudge => _pillarEntry.nudge;

        /// <summary>The metres it can go sideways and along, from where the game puts it.</summary>
        public Bounds1 PillarSideways => _hasDeck ? _deck.Sideways(BridgePillars.WidthOf(EntityManager, _pillar)) : default;
        public Bounds1 PillarAlong => _hasDeck ? new Bounds1(_deck.back, _deck.forward) : default;

        /// <summary>The installed pillars.</summary>
        public PillarModels PillarModels => _pillarSystem.Models;

        private void CreatePillars()
        {
            _pillarSystem = World.GetOrCreateSystemManaged<DressedPillarSystem>();
            _pillarQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<RoadDressing>() },
                Any = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Node>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        // ----- per frame ------------------------------------------------------------

        private void UpdatePillars(bool onMap)
        {
            _pointed = Entity.Null;
            _pointedOwner = Entity.Null;
            if (HasPillar && !ReadSelected()) DeselectPillar();
            // Removing the pillar deselects it, which empties the list.
            for (int i = 0; i < _pillarRequests.Count; i++) CarryOut(_pillarRequests[i].action, _pillarRequests[i].metres, _pillarRequests[i].model);
            _pillarRequests.Clear();
            if (!onMap) return;
            // The game names the road for a hit on something that belongs to one, and next to that
            // the thing itself.
            if (GetRaycastResult(out Entity _, out RaycastHit hit) && BridgePillars.IsPillar(EntityManager, hit.m_HitEntity, out Entity owner))
            {
                _pointed = hit.m_HitEntity;
                _pointedOwner = owner;
                _refusal = GetPillarRefusal(owner, _pointed);
            }
            else if (ResetPicked && EntityManager.HasComponent<Edge>(HitEntity)) _hovered = HitEntity;
        }

        private string GetPillarRefusal(Entity owner, Entity pillar)
        {
            if (ResetPicked) return BridgePillars.HasChanges(EntityManager, owner) ? null : kMsgNothingChanged;
            switch (BridgePillars.GetRefusal(EntityManager, owner, pillar))
            {
                case PillarRefusal.Owned: return kMsgPillarOwned;
                case PillarRefusal.Fixed: return kMsgPillarFixed;
                default: return null;
            }
        }

        /// <summary>Finds the selected pillar again and reads its entry. False when it is
        /// gone.</summary>
        private bool ReadSelected()
        {
            if (!EntityManager.Exists(_pillarOwner) || EntityManager.HasComponent<Deleted>(_pillarOwner)) return false;
            bool isChanged = BridgePillars.TryFind(EntityManager, _pillarOwner, _pillarEntry.part, _pillarEntry.place, out RoadDressing entry);
            if (isChanged && entry.Removed) return false;
            _pillar = FindPillar(_pillarOwner, _pillarEntry.part, isChanged ? entry.stands : _pillarEntry.place);
            if (_pillar == Entity.Null)
            {
                // Given back as the game has it, and the game has not done so yet.
                _pillar = FindPillar(_pillarOwner, _pillarEntry.part, _pillarEntry.stands);
                return _pillar != Entity.Null;
            }
            if (!isChanged && !BridgePillars.TryRead(EntityManager, _pillarOwner, _pillar, out entry)) return false;
            _pillarEntry = entry;
            ReadDeck();
            return true;
        }

        /// <summary>Reads how far the pillar can go, from where the game puts it.</summary>
        private void ReadDeck()
        {
            Transform transform = EntityManager.GetComponentData<Transform>(_pillar);
            transform.m_Position = _pillarEntry.place;
            _hasDeck = BridgeDeck.TryRead(EntityManager, _pillarOwner, transform, out _deck);
        }

        private Entity FindPillar(Entity owner, PillarPart part, float3 position)
        {
            BridgePillars.Collect(EntityManager, owner, _support);
            Entity best = Entity.Null;
            float nearest = kSamePillar;
            for (int i = 0; i < _support.Count; i++)
            {
                if (BridgePillars.PartOf(EntityManager, _support[i]) != part) continue;
                float distance = math.distance(EntityManager.GetComponentData<Transform>(_support[i]).m_Position, position);
                if (distance >= nearest) continue;
                nearest = distance;
                best = _support[i];
            }
            return best;
        }

        // Metres. Two columns of a support are further apart.
        private const float kSamePillar = 0.3f;

        private void DeselectPillar()
        {
            _pillarOwner = Entity.Null;
            _pillar = Entity.Null;
            _pillarEntry = default;
            _hasDeck = false;
            _pillarRequests.Clear();
        }

        // ----- clicks ---------------------------------------------------------------

        private void ClickPillar()
        {
            if (ResetPicked)
            {
                ResetPillars();
                return;
            }
            if (_pointed == Entity.Null)
            {
                ShowMessage(kMsgNoPillar);
                return;
            }
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            if (!BridgePillars.TryRead(EntityManager, _pointedOwner, _pointed, out RoadDressing entry)) return;
            _pillarOwner = _pointedOwner;
            _pillar = _pointed;
            _pillarEntry = entry;
            ReadDeck();
        }

        /// <summary>Gives the pillars back as the game has them: of the support that was clicked,
        /// or below a road, with Shift a stretch, with those at both its ends.</summary>
        private void ResetPillars()
        {
            _owners.Clear();
            if (_pointed != Entity.Null && (!_shift || !EntityManager.HasComponent<Edge>(_pointedOwner))) _owners.Add(_pointedOwner);
            else
            {
                Entity road = _hovered != Entity.Null ? _hovered : _pointedOwner;
                if (road == Entity.Null)
                {
                    ShowMessage(kMsgNoPillar);
                    return;
                }
                CollectTargets(road);
                for (int i = 0; i < _route.Count; i++)
                {
                    if (!EntityManager.HasComponent<Edge>(_route[i].edge)) continue;
                    var ends = EntityManager.GetComponentData<Edge>(_route[i].edge);
                    _owners.Add(_route[i].edge);
                    _owners.Add(ends.m_Start);
                    _owners.Add(ends.m_End);
                }
            }
            int changed = 0;
            foreach (Entity owner in _owners) changed += BridgePillars.Reset(EntityManager, owner);
            if (changed == 0) ShowMessage(kMsgNothingChanged);
            log.Debug($"RoadDressingToolSystem: {changed} pillars reset");
            _nextRefresh = 0f;
        }

        // ----- what the window does with the selected pillar ----------------------------

        /// <summary>A button or value of the window, about the selected pillar.</summary>
        public void RequestPillar(PillarAction action, float metres = 0f, Entity model = default)
        {
            if (HasPillar) _pillarRequests.Add((action, metres, model));
        }

        private void CarryOut(PillarAction action, float metres, Entity model)
        {
            switch (action)
            {
                case PillarAction.Model: SetPillarModel(model); break;
                case PillarAction.Along: SetPillarAlong(metres); break;
                case PillarAction.Across: SetPillarAcross(metres); break;
                case PillarAction.Remove: RemovePillar(); break;
                case PillarAction.Reset: ResetPillar(); break;
            }
        }

        private void RemovePillar()
        {
            RoadDressing entry = _pillarEntry;
            entry.side = RoadDressing.kRemoved;
            BridgePillars.Write(EntityManager, _pillarOwner, entry);
            log.Debug($"RoadDressingToolSystem: a {entry.part} of {_pillarOwner.Index} removed");
            DeselectPillar();
            _nextRefresh = 0f;
        }

        private void SetPillarModel(Entity model)
        {
            if (model != Entity.Null && PillarModels.PartOf(EntityManager, model) != _pillarEntry.part) return;
            RoadDressing entry = _pillarEntry;
            PillarModels.Name(ref entry, model);
            WritePillar(entry);
        }

        private void SetPillarAcross(float metres)
        {
            if (IsPillarHeld) return;
            Bounds1 sideways = PillarSideways;
            RoadDressing entry = _pillarEntry;
            entry.nudge.x = math.clamp(metres, sideways.min, sideways.max);
            WritePillar(entry);
        }

        /// <summary>The other parts of the support go along.</summary>
        private void SetPillarAlong(float metres)
        {
            if (IsPillarHeld) return;
            float along = math.clamp(metres, _deck.back, _deck.forward);
            CollectSupport();
            for (int i = 0; i < _support.Count; i++)
            {
                if (_support[i] == _pillar || BridgePillars.IsAttached(EntityManager, _support[i])
                    || !BridgePillars.TryRead(EntityManager, _pillarOwner, _support[i], out RoadDressing part)) continue;
                part.nudge.y = math.dot(part.heading, _pillarEntry.heading) < 0f ? -along : along;
                BridgePillars.Write(EntityManager, _pillarOwner, part);
            }
            RoadDressing entry = _pillarEntry;
            entry.nudge.y = along;
            WritePillar(entry);
        }

        /// <summary>The pillars that stand with the selected one: the game gives them the same
        /// number, and they stand as far along the road.</summary>
        private void CollectSupport()
        {
            BridgePillars.Collect(EntityManager, _pillarOwner, _support);
            for (int i = _support.Count - 1; i >= 0; i--)
            {
                bool isPart = EntityManager.GetComponentData<Game.Objects.Aligned>(_support[i]).m_SubObjectIndex == _pillarEntry.index;
                if (isPart)
                {
                    // Supports at both ends of a road have one number.
                    float2 between = EntityManager.GetComponentData<Transform>(_support[i]).m_Position.xz - _pillarEntry.stands.xz;
                    isPart = math.abs(math.dot(between, _pillarEntry.heading)) < kSameSupport;
                }
                if (!isPart) _support.RemoveAt(i);
            }
        }

        // Metres along the road.
        private const float kSameSupport = 2f;

        private void ResetPillar()
        {
            RoadDressing entry = _pillarEntry;
            entry.modelType = default;
            entry.modelName = default;
            entry.nudge = default;
            if (_pillarEntry.nudge.y != 0f) SetPillarAlong(0f);
            WritePillar(entry);
        }

        private void WritePillar(RoadDressing entry)
        {
            BridgePillars.Write(EntityManager, _pillarOwner, entry);
            // The window shows it at once; the pillar itself follows in this frame.
            _pillarEntry = entry;
            _nextRefresh = 0f;
        }

        // ----- overlays ---------------------------------------------------------------

        private void CollectPillarRings(List<HoverRing> rings)
        {
            RefreshChangedPillars();
            for (int i = 0; i < _changedPillars.Count; i++)
                rings.Add(new HoverRing { position = OnGround(_changedPillars[i]), diameter = kPlaceRingDiameter, style = HoverRingStyle.Selected });
            if (HasPillar && EntityManager.Exists(_pillar)) AddPillarRing(rings, _pillar, HoverRingStyle.Selected);
            if (_pointed != Entity.Null && _pointed != _pillar && EntityManager.Exists(_pointed))
                AddPillarRing(rings, _pointed, _refusal != null ? HoverRingStyle.Locked : PointedStyle);
            if (_hovered == Entity.Null || !EntityManager.HasComponent<Curve>(_hovered)) return;
            AddRoadRing(rings, _hovered, PointedStyle);
            if (!_shift) return;
            CollectTargets(_hovered);
            for (int i = 1; i < _route.Count && i <= kRouteMaxRings; i++) AddRoadRing(rings, _route[i].edge, HoverRingStyle.Normal);
        }

        private void AddPillarRing(List<HoverRing> rings, Entity pillar, HoverRingStyle style)
        {
            rings.Add(new HoverRing
            {
                position = OnGround(EntityManager.GetComponentData<Transform>(pillar).m_Position),
                diameter = math.clamp(BridgePillars.WidthOf(EntityManager, pillar) + 2f, kPlaceRingDiameter, 60f),
                style = style,
            });
        }

        /// <summary>At the foot of a pillar, whose own place is up at the deck.</summary>
        private float3 OnGround(float3 position)
        {
            TerrainHeightData heights = _terrainSystem.GetHeightData();
            position.y = TerrainUtils.SampleHeight(ref heights, position);
            return position;
        }

        private void RefreshChangedPillars()
        {
            if (!IsRefreshDue(out float3 center)) return;
            _changedPillars.Clear();
            _nearPillars.Clear();
            using (var owners = _pillarQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < owners.Length; i++)
                {
                    if (!IsInView(EntityManager, owners[i])) continue;
                    var entries = EntityManager.GetBuffer<RoadDressing>(owners[i], isReadOnly: true);
                    for (int k = 0; k < entries.Length; k++)
                    {
                        if (entries[k].kind != RoadDressingKind.Pillar) continue;
                        float distanceSq = math.distancesq(entries[k].stands, center);
                        if (distanceSq <= kRingMaxDistance * kRingMaxDistance) _nearPillars.Add((distanceSq, entries[k].stands));
                    }
                }
            }
            _nearPillars.Sort((a, b) => a.distanceSq.CompareTo(b.distanceSq));
            for (int i = 0; i < _nearPillars.Count && i < kMaxDressedRings; i++) _changedPillars.Add(_nearPillars[i].position);
        }
    }
}
