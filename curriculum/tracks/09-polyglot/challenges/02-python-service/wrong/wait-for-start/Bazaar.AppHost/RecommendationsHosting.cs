using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Microsoft.Extensions.Hosting;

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
            .WithEnvironment("BAZAAR_ENVIRONMENT", builder.Environment.EnvironmentName)
            .WithHttpHealthCheck("/health");

        if (builder.ExecutionContext.IsRunMode && builder.Environment.IsDevelopment() &&
            builder.Configuration["Parameters:recommendations-fixtures"] == "true")
        {
            recommendations.WithEnvironment("BAZAAR_ACADEMY_RECOMMENDATIONS_FIXTURES", "true");
        }

        api.WithReference(recommendations).WaitForStart(recommendations);
    }
}
