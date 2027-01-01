using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Signs;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // The persistent overlay: what the pages of the tool ring one at a time, all at once. A ring around
    // each road near the camera with streetlights, edging or wires of the player's, and a small one at
    // each pillar and sign the player changed.
    public partial class RoadDressingToolSystem
    {
        private EntityQuery _keptQuery;
        private NearbyChanges _kept;
        private readonly List<float3> _keptSigns = new List<float3>();

        public override void CollectPersistentRings(float3 cameraPosition, List<HoverRing> rings)
        {
            if (_kept == null)
            {
                _kept = new NearbyChanges(IsDressed, kMaxDressedRings);
                _keptQuery = GetEntityQuery(new EntityQueryDesc
                {
                    // Nodes have pillars, and a sound barrier is stored in the road's upgrades only.
                    Any = new[] { ComponentType.ReadOnly<RoadDressing>(), ComponentType.ReadOnly<Upgraded>() },
                    None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
                });
            }
            if (_kept.Refresh(EntityManager, _keptQuery, cameraPosition)) FindEditedSigns(cameraPosition);

            for (int i = 0; i < _kept.Entities.Count; i++)
            {
                Entity owner = _kept.Entities[i];
                if (!EntityManager.Exists(owner)) continue;
                if (!IsRoadRinged(owner) && HasDressedSides(owner) && SpeedLimitUtils.IsEligible(EntityManager, owner)) AddRoadRing(rings, owner, HoverRingStyle.Selected);
                if (!EntityManager.HasBuffer<RoadDressing>(owner)) continue;
                var entries = EntityManager.GetBuffer<RoadDressing>(owner, isReadOnly: true);
                for (int k = 0; k < entries.Length; k++)
                    if (entries[k].kind == RoadDressingKind.Pillar && !IsPillarRinged(entries[k].stands)) AddKeptRing(rings, OnGround(entries[k].stands));
            }
            // The Signs page rings the same ones.
            if (IsActive && Kind == RoadDressingKind.Signs) return;
            for (int i = 0; i < _keptSigns.Count; i++) AddKeptRing(rings, _keptSigns[i]);
        }

        /// <summary>Whether the open page rings this road already (CollectRings).</summary>
        private bool IsRoadRinged(Entity road)
            => IsActive && (road == _hovered || (Kind != RoadDressingKind.Pillar && Kind != RoadDressingKind.Signs && _dressed.Contains(road)));

        /// <summary>Whether the Pillar page is open and rings this one already.</summary>
        private bool IsPillarRinged(float3 stands) => IsActive && Kind == RoadDressingKind.Pillar && _changedPillars.Contains(stands);

        private static void AddKeptRing(List<HoverRing> rings, float3 position)
            => rings.Add(new HoverRing { position = position, diameter = kPlaceRingDiameter, style = HoverRingStyle.Selected });

        private bool IsDressed(Entity owner) => EntityManager.HasBuffer<RoadDressing>(owner) || HasDressedSides(owner);

        /// <summary>Whether the road has anything but pillars of the player's.</summary>
        private bool HasDressedSides(Entity road)
        {
            if (!EntityManager.HasComponent<Edge>(road)) return false;
            if (EntityManager.HasBuffer<RoadDressing>(road))
            {
                var entries = EntityManager.GetBuffer<RoadDressing>(road, isReadOnly: true);
                for (int i = 0; i < entries.Length; i++)
                    if (entries[i].kind != RoadDressingKind.Pillar) return true;
            }
            return SoundBarriers.Get(EntityManager, road) != RoadSides.None && !BuildingRoads.IsLocked(EntityManager, road);
        }

        private void FindEditedSigns(float3 center)
        {
            _keptSigns.Clear();
            // There are none in tunnels.
            if (IsUndergroundShown) return;
            var signs = new List<RoadSign>();
            _signSystem.CollectSigns(signs);
            for (int i = 0; i < signs.Count && _keptSigns.Count < kMaxDressedRings; i++)
                if (signs[i].edited && math.distancesq(signs[i].position, center) <= kRingMaxDistance * kRingMaxDistance) _keptSigns.Add(signs[i].position);
        }
    }
}
