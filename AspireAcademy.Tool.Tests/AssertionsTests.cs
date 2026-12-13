extern alias tool;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using AspireAcademy.Grader.Runner;
using tool::AspireAcademy.Tool.Grading;
using Microsoft.Extensions.DependencyInjection;

namespace AspireAcademy.Tool.Tests;

public class AssertionsTests
{
    static Task<List<CheckResult>> Evaluate(Action<IDistributedApplicationTestingBuilder> configure, params CheckSpec[] checks) =>
        Evaluate(CheckModes.Run, configure, checks);

    static async Task<List<CheckResult>> Evaluate(string mode, Action<IDistributedApplicationTestingBuilder> configure, params CheckSpec[] checks)
    {
        var builder = DistributedApplicationTestingBuilder.Create(CheckRunner.ArgsFor(new CheckRequest { Mode = mode }), (options, _) =>
        {
            options.AssemblyName = typeof(AssertionsTests).Assembly.GetName().Name;
            options.DisableDashboard = true;
        });
        configure(builder);
        return await CheckRunner.EvaluateAsync(builder, new CheckRequest { Checks = [.. checks], Mode = mode });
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
    public async Task PresentFalseRulesThingsOut()
    {
        var results = await Evaluate(Shop,
            new() { Id = "no-ref", Type = "reference", From = "cache", To = "web", Present = false },
            new() { Id = "has-ref", Type = "reference", From = "web", To = "cache", Present = false },
            new() { Id = "no-owner", Type = "env", Resource = "ghost", Variable = "X", Present = false },
            new() { Id = "no-resource", Type = "resource", Resource = "ghost", Present = false });

        Assert.True(results.Single(r => r.Id == "no-ref").Passed);
        Assert.Contains("rules out", results.Single(r => r.Id == "has-ref").Message);
        Assert.Contains("No resource named 'ghost'", results.Single(r => r.Id == "no-owner").Message);
        Assert.True(results.Single(r => r.Id == "no-resource").Passed);
    }

    [Fact]
    public async Task HttpCheckSendsBodyAndReadsJsonAndHeaders()
    {
        HttpMethod? method = null;
        string? body = null;
        using var client = new HttpClient(new Stub(async request =>
        {
            method = request.Method;
            body = request.Content is null ? null : await request.Content.ReadAsStringAsync();
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("[{\"id\":1,\"name\":\"Mug\",\"price\":12.5}]", System.Text.Encoding.UTF8, "application/json"),
            };
            response.Headers.Add("Age", "3");
            return response;
        })) { BaseAddress = new Uri("http://api") };

        var ok = await CheckRunner.RequestAsync(client, new CheckSpec
        {
            Resource = "api", Method = "post", Path = "/products", Body = "{\"name\":\"Mug\"}",
            Json = new() { ["/0/name"] = "Mug", ["/0/price"] = "12.5" }, Headers = new() { ["Age"] = "" }, NotContains = "secret",
        }, default);
        Assert.Null(ok);
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal("{\"name\":\"Mug\"}", body);

        Assert.Equal("POST /products on 'api': /0/price is 12.5, expected 10.",
            await CheckRunner.RequestAsync(client, new CheckSpec { Resource = "api", Method = "POST", Path = "/products", Json = new() { ["/0/price"] = "10" } }, default));
        Assert.Contains("nothing at /5/name",
            await CheckRunner.RequestAsync(client, new CheckSpec { Resource = "api", Path = "/products", Json = new() { ["/5/name"] = "Mug" } }, default));
        Assert.Contains("no 'X-Cache' response header",
            await CheckRunner.RequestAsync(client, new CheckSpec { Resource = "api", Path = "/products", Headers = new() { ["X-Cache"] = "" } }, default));
        Assert.Contains("contains 'mug', and it shouldn't",
            await CheckRunner.RequestAsync(client, new CheckSpec { Resource = "api", Path = "/products", NotContains = "mug" }, default));
    }

    sealed class Stub(Func<HttpRequestMessage, Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => handle(request);
    }

    [Fact]
    public async Task WaitingForCompletionIsNotWaitingForReady()
    {
        var results = await Evaluate(b =>
        {
            var cache = b.AddRedis("cache");
            b.AddContainer("web", "nginx").WaitForCompletion(cache);
        }, new CheckSpec { Id = "d", Type = "waitsFor", From = "web", To = "cache" });

        Assert.False(results[0].Passed);
        Assert.Contains("WaitForCompletion", results[0].Message);
    }

    [Fact]
    public async Task RuntimeChecksDontReuseTheLearnersData()
    {
        var builder = DistributedApplicationTestingBuilder.Create([], (options, _) =>
        {
            options.AssemblyName = typeof(AssertionsTests).Assembly.GetName().Name;
            options.DisableDashboard = true;
        });
        builder.AddRedis("cache").WithDataVolume().WithLifetime(ContainerLifetime.Persistent).WithBindMount("./conf", "/usr/local/etc/redis");
        await using var app = await builder.BuildAsync();
        var model = app.Services.GetRequiredService<DistributedApplicationModel>();

        CheckRunner.IsolateFromLearnerData(model);

        var cache = model.Resources.Single(r => r.Name == "cache");
        Assert.Equal(ContainerLifetime.Session, Assert.Single(cache.Annotations.OfType<ContainerLifetimeAnnotation>()).Lifetime);
        var mount = Assert.Single(cache.Annotations.OfType<ContainerMountAnnotation>());
        Assert.Equal(ContainerMountType.BindMount, mount.Type);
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
    public async Task VolumeAndCommandChecks()
    {
        CheckSpec[] checks =
        [
            new() { Id = "volume", Type = "volume", Resource = "cache" },
            new() { Id = "command", Type = "command", Resource = "cache", Value = "flush" },
        ];
        var passing = await Evaluate(b => b.AddRedis("cache").WithDataVolume()
            .WithCommand("flush", "Flush cache", _ => Task.FromResult(CommandResults.Success())), checks);
        Assert.All(passing, r => Assert.True(r.Passed, $"{r.Id}: {r.Message}"));

        var failing = await Evaluate(b => b.AddRedis("cache"), checks);
        Assert.All(failing, r => Assert.False(r.Passed, r.Id));
        Assert.Contains("no data volume", failing[0].Message);
        Assert.Contains("no 'flush' command", failing[1].Message);
    }

    [Fact]
    public async Task PublishModeSeesThePublishModel()
    {
        static void App(IDistributedApplicationTestingBuilder b)
        {
            if (b.ExecutionContext.IsPublishMode)
            {
                b.AddParameter("prod-only");
            }
        }
        var check = new CheckSpec { Id = "p", Type = "resource", Resource = "prod-only" };
        Assert.True((await Evaluate(CheckModes.Publish, App, check)).Single().Passed);
        Assert.False((await Evaluate(CheckModes.Run, App, check)).Single().Passed);
    }

    [Theory]
    [InlineData("Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3, Duration: 2 s - Bazaar.Tests.dll (net10.0)", 0, 3)]
    [InlineData("Failed!  - Failed:     1, Passed:     2, Skipped:     0, Total:     3", 1, 2)]
    [InlineData("Build FAILED.", 0, 0)]
    public void ParsesTestSummaries(string output, int failed, int passed) =>
        Assert.Equal((failed, passed), TestCheck.ParseSummary(output));

    [Fact]
    public async Task UnknownTypeFails()
    {
        var results = await Evaluate(_ => { }, new CheckSpec { Id = "x", Type = "nope" });
        Assert.False(results.Single().Passed);
    }
}
