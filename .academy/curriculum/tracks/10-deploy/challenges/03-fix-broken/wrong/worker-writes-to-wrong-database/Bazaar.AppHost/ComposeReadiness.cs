using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Docker;
using Aspire.Hosting.Docker.Resources.ServiceNodes;

static class ComposeReadiness
{
    public static void WithPostgresReadiness(this IResourceBuilder<DockerComposeEnvironmentResource> target) =>
        target.ConfigureComposeFile(file =>
        {
            file.Services["postgres"].Environment["POSTGRES_DB"] = "catalogdb";
            file.Services["postgres"].Healthcheck = new Healthcheck
            {
                Test = ["CMD", "pg_isready", "-h", "127.0.0.1"],
                Interval = "1s",
                Timeout = "2s",
                Retries = 30,
                StartPeriod = "5s"
            };

            foreach (var name in new[] { "api", "worker" })
            {
                if (file.Services[name].DependsOn.TryGetValue("postgres", out var dependency))
                {
                    dependency.Condition = "service_healthy";
                }
            }

            file.Services["worker"].Environment["ConnectionStrings__catalogdb"] =
                "Host=postgres;Port=5432;Username=postgres;Password=${CATALOG_PASSWORD};Database=postgres";
        });
}
