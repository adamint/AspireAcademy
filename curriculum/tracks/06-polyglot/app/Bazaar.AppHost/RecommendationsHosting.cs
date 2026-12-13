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

        if (builder.ExecutionContext.IsRunMode && builder.Configuration["Parameters:recommendations-fixtures"] == "true")
        {
            recommendations.WithEnvironment("BAZAAR_ACADEMY_RECOMMENDATIONS_FIXTURES", "true");
        }

        api.WithReference(recommendations).WaitFor(recommendations);
    }
}
