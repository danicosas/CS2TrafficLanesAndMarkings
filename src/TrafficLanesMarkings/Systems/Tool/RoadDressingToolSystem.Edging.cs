using System.Collections.Generic;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Dressing;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>What a click puts along the picked sides of a road. Part of the UI contract
    /// (hooks/useRoadDressing.ts).</summary>
    public enum EdgingChoice
    {
        /// <summary>Takes away what is there.</summary>
        None = 0,
        /// <summary>The game's own sound barrier.</summary>
        SoundBarrier = 1,
        /// <summary>A guardrail or fence, the picked model.</summary>
        Model = 2,
    }

    // The page for the sides of a road: nothing, the game's sound barrier, or a guardrail or fence.
    // RoadEdging writes them and RoadEdgingSystem puts the models up.
    public partial class RoadDressingToolSystem
    {
        public const string kHintEdging = "roadDressing.edging";
        public const string kHintEdgingReset = "roadDressing.edging.reset";
        public const string kMsgEdgingTunnel = "roadDressing.edging.tunnel";
        public const string kMsgEdgingPick = "roadDressing.edging.pick";
        public const string kMsgBarrierRoadType = "roadDressing.edging.barrierRoadType";
        public const string kMsgBarrierRaised = "roadDressing.edging.barrierRaised";
        public const string kMsgEdgingRoutePart = "roadDressing.edging.routePart";
        public const string kMsgNothingChanged = "roadDressing.nothingChanged";

        private RoadEdgingSystem _edging;

        /// <summary>The sides a click is about, as seen along the road.</summary>
        public RoadSides EdgingSides { get; private set; } = RoadSides.Both;

        public EdgingChoice EdgingPick { get; private set; } = EdgingChoice.Model;

        /// <summary>The guardrail or fence; Entity.Null while none was picked.</summary>
        public Entity EdgingModel { get; private set; }

        /// <summary>The installed guardrails and fences.</summary>
        public EdgingModels EdgingModels => _edging.Models;

        private void CreateEdging() => _edging = World.GetOrCreateSystemManaged<RoadEdgingSystem>();

        public void SetEdgingSides(int sides)
        {
            if (sides < (int)RoadSides.Left || sides > (int)RoadSides.Both) return;
            EdgingSides = (RoadSides)sides;
            ResetPicked = false;
        }

        public void SetEdgingPick(int pick)
        {
            if (pick < (int)EdgingChoice.None || pick > (int)EdgingChoice.Model) return;
            EdgingPick = (EdgingChoice)pick;
            ResetPicked = false;
        }

        public void SetEdgingModel(Entity model)
        {
            EdgingModel = model;
            EdgingPick = EdgingChoice.Model;
            ResetPicked = false;
        }

        private string GetEdgingRefusal(Entity edge, RoadDressingRefusal refusal)
        {
            if (ResetPicked) return kMsgNothingChanged;
            if (refusal == RoadDressingRefusal.Tunnel) return kMsgEdgingTunnel;
            if (EdgingPick == EdgingChoice.Model) return EdgingModel == Entity.Null ? kMsgEdgingPick : null;
            if (EdgingPick == EdgingChoice.None) return null;
            switch (SoundBarriers.GetRefusal(EntityManager, edge, EdgingSides))
            {
                case SoundBarrierRefusal.RoadType: return kMsgBarrierRoadType;
                case SoundBarrierRefusal.Raised: return kMsgBarrierRaised;
                default: return null;
            }
        }

        private bool DressEdging(Entity edge, bool flipped)
        {
            RoadSides sides = flipped ? ParkingRestrictionUtils.Flip(EdgingSides) : EdgingSides;
            switch (EdgingPick)
            {
                case EdgingChoice.None: return RoadEdging.Clear(EntityManager, edge, sides);
                case EdgingChoice.SoundBarrier: return RoadEdging.SetBarrier(EntityManager, edge, sides);
                default:
                    var named = new RoadDressing();
                    EdgingModels.Name(ref named, EdgingModel);
                    return RoadEdging.SetModel(EntityManager, edge, sides, named);
            }
        }

        private void AddEdgingRings(List<HoverRing> rings, Entity edge)
        {
            float halfWidth = EntityManager.GetComponentData<NetCompositionData>(EntityManager.GetComponentData<Composition>(edge).m_Edge).m_Width * 0.5f;
            if ((EdgingSides & RoadSides.Left) != 0) AddPlaceRing(rings, edge, new float2(-halfWidth, 0f));
            if ((EdgingSides & RoadSides.Right) != 0) AddPlaceRing(rings, edge, new float2(halfWidth, 0f));
        }
    }
}
