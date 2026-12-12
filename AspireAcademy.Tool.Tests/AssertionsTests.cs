using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using AspireAcademy.Grader.Runner;
using Microsoft.Extensions.DependencyInjection;

namespace AspireAcademy.Tool.Tests;

public class AssertionsTests
{
    static async Task<List<CheckResult>> Evaluate(Action<IDistributedApplicationTestingBuilder> configure, params CheckSpec[] checks)
    {
        var builder = DistributedApplicationTestingBuilder.Create([], (options, _) =>
        {
            options.AssemblyName = typeof(AssertionsTests).Assembly.GetName().Name;
            options.DisableDashboard = true;
        });
        configure(builder);
        return await CheckRunner.EvaluateAsync(builder, new CheckRequest { Checks = [.. checks] });
    }

    static void Shop(IDistributedApplicationTestingBuilder b)
    {
        var cache = b.AddRedis("cache");
        var pw = b.AddParameter("store-name", "Bazaar");
        b.AddContainer("web", "nginx")
            .WithHttpEndpoint(targetPort: 80)
            .WithExternalHttpEndpoints()
            .WithReference(cache)
            .WaitFor(cache)
            .WithEnvironment("Store__Name", pw)
            .WithHttpHealthCheck("/");
    }

    [Fact]
    public async Task PassingChecksPass()
    {
        var results = await Evaluate(Shop,
            new() { Id = "a", Type = "resource", Resource = "cache", Kind = "redis" },
            new() { Id = "b", Type = "resource", Resource = "cache", Kind = "container" },
            new() { Id = "c", Type = "reference", From = "web", To = "cache" },
            new() { Id = "d", Type = "waitsFor", From = "web", To = "cache" },
            new() { Id = "e", Type = "endpoint", Resource = "web", Scheme = "http", External = true },
            new() { Id = "f", Type = "env", Resource = "web", Variable = "Store__Name", Value = "Bazaar" },
            new() { Id = "g", Type = "env", Resource = "web", Variable = "ConnectionStrings__cache", Contains = "{cache.connectionString}" },
            new() { Id = "h", Type = "healthCheck", Resource = "web" },
            new() { Id = "i", Type = "parameter", Resource = "store-name", Secret = false });

        Assert.All(results, r => Assert.True(r.Passed, $"{r.Id}: {r.Message}"));
    }

    [Fact]
    public async Task FailingChecksExplainWhy()
    {
        var results = await Evaluate(b => b.AddContainer("web", "nginx").WithHttpEndpoint(targetPort: 80),
            new() { Id = "a", Type = "resource", Resource = "cache", Hint = "add redis" },
            new() { Id = "b", Type = "resource", Resource = "web", Kind = "project" },
            new() { Id = "c", Type = "reference", From = "web", To = "cache" },
            new() { Id = "d", Type = "endpoint", Resource = "web", External = true },
            new() { Id = "e", Type = "env", Resource = "web", Variable = "Store__Name" },
            new() { Id = "f", Type = "healthCheck", Resource = "web" },
            new() { Id = "g", Type = "parameter", Resource = "web" });

        Assert.All(results, r => Assert.False(r.Passed, r.Id));
        Assert.Equal("add redis", results[0].Hint);
        Assert.Contains("Found: web", results[0].Message);
        Assert.Contains("ContainerResource", results[1].Message);
        Assert.Contains("not a parameter", results[6].Message);
    }

    [Fact]
    public async Task UnknownTypeFails()
    {
        var results = await Evaluate(_ => { }, new CheckSpec { Id = "x", Type = "nope" });
        Assert.False(results.Single().Passed);
    }
}
