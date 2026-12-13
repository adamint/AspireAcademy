using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Configuration;

static class WorkerDeploymentExtensions
{
    public static IResourceBuilder<T> WithDeploymentBroker<T>(
        this IResourceBuilder<T> worker, IResourceBuilder<RabbitMQServerResource> messaging)
        where T : IResourceWithEnvironment
    {
        var builder = worker.ApplicationBuilder;
        using var settings = new ConfigurationManager();
        settings.SetBasePath(builder.AppHostDirectory)
            .AddJsonFile("worker-deployment.json", optional: true);

        var broker = settings["Broker"] ?? builder.Configuration["Parameters:worker-broker"];
        // An external deployment would supply the worker's broker configuration itself.
        if (builder.ExecutionContext.IsRunMode || broker != "external")
        {
            worker.WithReference(messaging);
        }

        return worker;
    }
}
