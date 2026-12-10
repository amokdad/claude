using System;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Engine;
using Vsd.Runtime.Engine.Ports;
using Vsd.Runtime.Plugins.Dataverse;

namespace Vsd.Runtime.Plugins
{
    /// <summary>Shared plumbing for all VSD plug-ins: resolves context, org service and tracing.</summary>
    public abstract class PluginBase : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var factory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));
            var tracing = (ITracingService)serviceProvider.GetService(typeof(ITracingService));
            // Runtime writes run as SYSTEM (null) so that assignment to any owner works; the caller is audited.
            var service = factory.CreateOrganizationService(null);

            try
            {
                ExecuteCore(new PluginContext(context, service, tracing));
            }
            catch (InvalidPluginExecutionException)
            {
                throw;
            }
            catch (WorkflowException ex)
            {
                tracing.Trace("VSD workflow rule violation: {0}", ex.Message);
                throw new InvalidPluginExecutionException(ex.Message, ex);
            }
            catch (Exception ex)
            {
                tracing.Trace("VSD plug-in failure: {0}", ex);
                throw new InvalidPluginExecutionException($"VSD runtime error: {ex.Message}", ex);
            }
        }

        protected abstract void ExecuteCore(PluginContext ctx);
    }

    public sealed class PluginContext
    {
        /// <summary>Test hook only; production always uses the system clock.</summary>
        internal static IClock ClockOverride { get; set; }

        public PluginContext(IPluginExecutionContext execution, IOrganizationService service, ITracingService tracing)
        {
            Execution = execution;
            Service = service;
            Tracing = tracing;
            Clock = ClockOverride ?? new SystemClock();
            Definitions = new DataverseDefinitionStore(service);
            Cases = new DataverseCaseRepository(service, Definitions);
            Runtime = new WorkflowRuntime(Definitions, Cases, new EngineServices
            {
                Workload = new DataverseWorkload(service),
                Actions = new DataverseActionGateway(service),
                Clock = Clock,
            });
        }

        public IPluginExecutionContext Execution { get; }
        public IOrganizationService Service { get; }
        public IClock Clock { get; }
        public ITracingService Tracing { get; }
        public DataverseDefinitionStore Definitions { get; }
        public DataverseCaseRepository Cases { get; }
        public WorkflowRuntime Runtime { get; }

        public Entity Target => Execution.InputParameters.Contains("Target") ? Execution.InputParameters["Target"] as Entity : null;

        /// <summary>The definition user id for the calling Dataverse user (org.users[].dataverseId), else the raw guid.</summary>
        public string ActingUser(ServiceModel model)
        {
            var id = Execution.InitiatingUserId;
            var match = model?.Users.Values.FirstOrDefault(u => Guid.TryParse(u.DataverseId, out var g) && g == id);
            return match?.Id ?? id.ToString();
        }
    }
}
