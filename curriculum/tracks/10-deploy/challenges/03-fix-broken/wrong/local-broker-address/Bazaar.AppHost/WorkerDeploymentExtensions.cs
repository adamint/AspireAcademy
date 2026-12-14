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

        if (builder.ExecutionContext.IsRunMode || settings["Broker"] != "external")
        {
            worker.WithReference(messaging);
        }

        if (builder.ExecutionContext.IsPublishMode)
        {
            worker.WithEnvironment("ConnectionStrings__messaging", "amqp://localhost:5672");
        }

        return worker;
    }
}
