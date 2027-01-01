using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Dressing;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // The page for the overhead wires of trams and trains: on the roads and tracks that are clicked
    // the wires, their poles or both are hidden, by OverheadWireSystem. Two policies of the City
    // settings window do the same for the whole city.
    public partial class RoadDressingToolSystem
    {
        public const string kHintWires = "roadDressing.wires";
        public const string kHintWiresReset = "roadDressing.wires.reset";
        public const string kMsgNoWires = "roadDressing.wires.none";
        public const string kMsgWiresRoutePart = "roadDressing.wires.routePart";

        private OverheadWireSystem _overhead;

        /// <summary>What a click hides; what is not in it is shown.</summary>
        public OverheadParts HiddenParts { get; private set; } = OverheadParts.Wires | OverheadParts.Poles;

        private void CreateWires() => _overhead = World.GetOrCreateSystemManaged<OverheadWireSystem>();

        public void SetHiddenParts(bool wires, bool poles)
        {
            HiddenParts = (wires ? OverheadParts.Wires : OverheadParts.None) | (poles ? OverheadParts.Poles : OverheadParts.None);
            ResetPicked = false;
        }

        /// <summary>Tracks too, unlike the other pages.</summary>
        private string GetWiresRefusal(Entity edge)
        {
            if (!SpeedLimitUtils.IsEligible(EntityManager, edge)) return kMsgNoWires;
            _overhead.Lines.Refresh();
            if (!_overhead.Lines.HasAny(edge)) return kMsgNoWires;
            if (BuildingRoads.IsLocked(EntityManager, edge)) return kMsgOwned;
            return ResetPicked ? kMsgNothingChanged : null;
        }

        private bool DressWires(Entity edge)
        {
            if (HiddenParts == OverheadParts.None) return RoadDressingUtils.Remove(EntityManager, edge, RoadDressingKind.Wires);
            return RoadDressingUtils.Set(EntityManager, edge, new RoadDressing { kind = RoadDressingKind.Wires, side = (byte)HiddenParts });
        }
    }
}
