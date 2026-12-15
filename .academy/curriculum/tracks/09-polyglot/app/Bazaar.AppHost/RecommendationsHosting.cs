using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;

static class RecommendationsHosting
{
    public static void AddRecommendations(this IDistributedApplicationBuilder builder, IResourceBuilder<DotnetProjectResource> api)
    {
        const string directory = "../recommendations";
        if (!Directory.Exists(Path.Combine(builder.AppHostDirectory, directory)))
        {
            return;
        }

        var recommendations = builder.AddUvicornApp("recommendations", directory, "main:app")
            .WithPip()
            .WithHttpHealthCheck("/health");

        api.WithReference(recommendations);
    }
}
