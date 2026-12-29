using Game.Tools;
using Unity.Entities;
using Unity.Jobs;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// Base of the TLM tools that change the roads themselves. Such a tool never touches a
    /// road: it writes definition entities (CreationDefinition, NetCourse, Updated), from which
    /// the game makes a preview, checks it and, on the click, builds it, as with the game's own
    /// road tool. This class owns the frame around that: when to throw the preview away and
    /// write a new one, and when to apply it.
    ///
    /// While the tool is active the game's NodeReductionSystem is off. It joins two roads of
    /// one type that meet in a straight line, so adding a node would dissolve a plain node next
    /// to it. When the tool stops, the system goes back to the state it was found in.
    /// </summary>
    public abstract partial class NetworkToolSystemBase : TLMToolSystemBase
    {
        private ToolOutputBarrier _toolOutputBarrier;
        private NodeReductionSystem _nodeReductionSystem;
        private EntityQuery _definitionQuery;
        private bool _holdsNodeReduction;
        private bool _nodeReductionWasEnabled;
        private bool _applyRequested;

        protected override void OnCreate()
        {
            base.OnCreate();
            _toolOutputBarrier = World.GetOrCreateSystemManaged<ToolOutputBarrier>();
            _nodeReductionSystem = World.GetOrCreateSystemManaged<NodeReductionSystem>();
            _definitionQuery = GetDefinitionQuery();
        }

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            _applyRequested = false;
            _nodeReductionWasEnabled = _nodeReductionSystem.Enabled;
            _holdsNodeReduction = true;
            _nodeReductionSystem.Enabled = false;
        }

        protected override void OnStopRunning()
        {
            RestoreNodeReduction();
            base.OnStopRunning();
        }

        protected override void OnDestroy()
        {
            RestoreNodeReduction();
            base.OnDestroy();
        }

        private void RestoreNodeReduction()
        {
            if (!_holdsNodeReduction) return;
            _holdsNodeReduction = false;
            _nodeReductionSystem.Enabled = _nodeReductionWasEnabled;
        }

        /// <summary>Builds the preview that is on screen, at the end of this update. The game
        /// applies what it made from the definitions of an earlier frame, so check first that
        /// there is a preview and that GetAllowApply() agrees.</summary>
        protected void RequestApply() => _applyRequested = true;

        /// <summary>Whether what the tool wants to show differs from the definitions it wrote
        /// last.</summary>
        protected abstract bool PreviewChanged();

        /// <summary>Writes the definitions of the preview, or nothing when there is nothing to
        /// show.</summary>
        protected abstract void WriteDefinitions(EntityCommandBuffer commandBuffer);

        protected sealed override JobHandle OnPreviewUpdate(JobHandle inputDeps)
        {
            bool apply = _applyRequested;
            _applyRequested = false;
            // The last condition: a road the preview was made from has gone.
            if (!apply && !PreviewChanged() && !m_ForceUpdate && !m_OriginalDeletedSystem.GetOriginalDeletedResult(1))
            {
                applyMode = ApplyMode.None;
                return inputDeps;
            }
            applyMode = apply ? ApplyMode.Apply : ApplyMode.Clear;
            inputDeps = DestroyDefinitions(_definitionQuery, _toolOutputBarrier, inputDeps);
            // After a click the next preview waits for the next frame, when the roads it is
            // about exist.
            if (!apply) WriteDefinitions(_toolOutputBarrier.CreateCommandBuffer());
            return inputDeps;
        }
    }
}
