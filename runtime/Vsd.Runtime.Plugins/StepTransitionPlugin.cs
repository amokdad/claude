namespace Vsd.Runtime.Plugins
{
    /// <summary>
    /// STUB. Registered on Update of the case table when the step outcome column changes.
    /// Will: load the published definition (config table vsd_servicedefinition), evaluate the outgoing
    /// transitions for the chosen outcome (conditions, parallel join rules, loop guards), move the case
    /// to the next step, assign it via the step's assignment strategy and start its SLA.
    /// </summary>
    public sealed class StepTransitionPlugin : PluginBase
    {
        protected override void ExecuteCore(PluginContext ctx)
        {
            ctx.Tracing.Trace("StepTransitionPlugin: message={0}, entity={1}, depth={2}",
                ctx.Execution.MessageName, ctx.Execution.PrimaryEntityName, ctx.Execution.Depth);
            if (ctx.Execution.Depth > 2) return; // guard against recursion
            // TODO(runtime workstream): implement transition engine.
        }
    }
}
