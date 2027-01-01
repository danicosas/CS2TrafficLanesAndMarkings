using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Flip: after Network Multitool's Invert segment. Points at a road; the preview shows it turned
    // round, a click turns it: the traffic of a one-way road runs the other way, and a road that
    // differs from side to side swaps its sides.
    //
    // The definition is the one the game's road tool writes when a road is replaced by its own type
    // from its end to its start (NetToolSystem.CreateReplacement): the road itself with
    // CreationFlags.Invert and its curve the other way round. The game turns its upgrades, trees and
    // elevations with it (GenerateEdgesSystem.GenerateEdge). Without CreationFlags.SubElevation,
    // which marks a road as one to pay for. The road stays the same one and with it its settings,
    // which RoadFlip changes to what they are seen the other way.
    //
    // The game's arrows on one-way roads are shown in this mode, also on the preview. After a click
    // the road is shown as it is now until the cursor leaves it or clicks again: another preview at
    // once would look as if nothing had happened.
    public partial class EditNetworkToolSystem
    {
        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHintFlip = "editNetwork.flip";
        public const string kMessageFlipPoint = "editNetwork.flip.point";
        public const string kMessageFlipOwned = "editNetwork.flip.owned";
        public const string kMessageFlipUnsupported = "editNetwork.flip.unsupported";
        public const string kMessageFlipRefused = "editNetwork.flip.refused";

        // The road a click would turn, or Entity.Null, and the one the current preview was written
        // for.
        private Entity _flip;
        private Entity _previewFlip;
        // The road turned last, while the cursor has not left it.
        private Entity _flipped;

        private void UpdateFlip()
        {
            Entity road = HitSomething ? HitEntity : Entity.Null;
            if (road != _flipped) _flipped = Entity.Null;
            if (!HitSomething) return;
            if (!EntityManager.HasComponent<Edge>(road) || !EntityManager.HasComponent<Road>(road))
            {
                _refusal = kMessageFlipPoint;
                return;
            }
            var curve = EntityManager.GetComponentData<Curve>(road).m_Bezier;
            MathUtils.Distance(curve.xz, CursorWorldPos.xz, out float t);
            _ringPosition = MathUtils.Position(curve, t);
            _ringDiameter = RoadWidth(road);
            if (CheckOwner(road, kMessageFlipOwned) is string owned) _refusal = owned;
            else if (!EntityManager.HasComponent<NetGeometryData>(PrefabOf(road)) || !CanJoin(road, PrefabOf(road))) _refusal = kMessageFlipUnsupported;
            else if (road != _flipped) _flip = road;
        }

        private void WriteFlip(EntityCommandBuffer commandBuffer) => WriteInPlace(commandBuffer, _flip, turned: true, owner: OwnerOf(_flip));

        /// <summary>The definition of a road that stays the same one in the same place, as it is or
        /// turned round. It gets the owner given; without one, a road that has one loses it
        /// (Unlock).</summary>
        private void WriteInPlace(EntityCommandBuffer commandBuffer, Entity road, bool turned, Entity owner)
        {
            var ends = EntityManager.GetComponentData<Edge>(road);
            Entity start = turned ? ends.m_End : ends.m_Start;
            Entity end = turned ? ends.m_Start : ends.m_End;
            Entity definition = commandBuffer.CreateEntity();
            commandBuffer.AddComponent(definition, new CreationDefinition
            {
                m_Original = road,
                m_Prefab = PrefabOf(road),
                m_Owner = owner,
                // Align keeps where the zoning grid starts at either end.
                m_Flags = turned ? CreationFlags.Align | CreationFlags.Invert : CreationFlags.Align,
            });
            commandBuffer.AddComponent(definition, default(Updated));
            var curve = EntityManager.GetComponentData<Curve>(road).m_Bezier;
            var course = MakeCourse(turned ? MathUtils.Invert(curve) : curve, start, end);
            course.m_StartPosition.m_Position = EntityManager.GetComponentData<Node>(start).m_Position;
            course.m_EndPosition.m_Position = EntityManager.GetComponentData<Node>(end).m_Position;
            course.m_StartPosition.m_Flags = CoursePosFlags.IsFirst;
            course.m_EndPosition.m_Flags = CoursePosFlags.IsLast;
            if (owner != Entity.Null && EntityManager.HasComponent<Elevation>(road)) HoldLevel(ref course);
            commandBuffer.AddComponent(definition, course);
        }

        private void FlipClicked()
        {
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            if (_flipped != Entity.Null)
            {
                // Shows it turned round again; the next click does it.
                _flipped = Entity.Null;
                return;
            }
            // Only what is on screen can be built; without a preview there is nothing yet.
            if (_flip == Entity.Null || _flip != _previewFlip) return;
            Entity turned = FindFlipPreview();
            if (turned == Entity.Null || !IsAllowed())
            {
                log.Debug($"EditNetworkToolSystem: edge {_flip.Index} not turned round");
                ShowMessage(kMessageFlipRefused);
                return;
            }
            log.Debug($"EditNetworkToolSystem: edge {_flip.Index} turned round");
            _segmentRules.Expect(RoadFlip.Read(EntityManager, _flip, turned));
            RequestApply();
            _flipped = _flip;
            _flip = Entity.Null;
            _previewFlip = Entity.Null;
        }

        /// <summary>The road of the preview that is the road turned round, or Entity.Null: the game
        /// can also make another road in its place, which would not be the same one.</summary>
        private Entity FindFlipPreview()
        {
            var ends = EntityManager.GetComponentData<Edge>(_flip);
            using (var edges = _previewEdgeQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    var temp = EntityManager.GetComponentData<Temp>(edges[i]);
                    if (temp.m_Original != _flip) continue;
                    var preview = EntityManager.GetComponentData<Edge>(edges[i]);
                    return (temp.m_Flags & (TempFlags.Delete | TempFlags.Replace | TempFlags.Combine)) == 0
                           && StandsFor(preview.m_Start, ends.m_End) && StandsFor(preview.m_End, ends.m_Start)
                        ? edges[i]
                        : Entity.Null;
                }
            }
            return Entity.Null;
        }
    }
}
