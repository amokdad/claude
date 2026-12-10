using System;
using Microsoft.Xrm.Sdk;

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
            var service = factory.CreateOrganizationService(context.UserId);

            try
            {
                ExecuteCore(new PluginContext(context, service, tracing));
            }
            catch (InvalidPluginExecutionException)
            {
                throw;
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
        public PluginContext(IPluginExecutionContext execution, IOrganizationService service, ITracingService tracing)
        {
            Execution = execution;
            Service = service;
            Tracing = tracing;
        }

        public IPluginExecutionContext Execution { get; }
        public IOrganizationService Service { get; }
        public ITracingService Tracing { get; }
    }
}
