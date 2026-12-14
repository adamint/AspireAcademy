extern alias tool;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using AspireAcademy.Grader.Runner;
using tool::AspireAcademy.Tool.Grading;
using Microsoft.Extensions.DependencyInjection;
using Google.Protobuf;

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
    public async Task GradingDistinguishesProbePathsParameterRequirednessAndAnnotations()
    {
        var results = await Evaluate(b =>
        {
            b.AddContainer("web", "nginx").WithHttpEndpoint(targetPort: 80).WithHttpHealthCheck("/health");
            b.AddParameter("optional").AsOptional();
        },
            new CheckSpec { Type = "healthCheck", Resource = "web", Path = "/health" },
            new CheckSpec { Type = "healthCheck", Resource = "web", Path = "/Health" },
            new CheckSpec { Type = "parameter", Resource = "optional", Required = false },
            new CheckSpec { Type = "parameter", Resource = "optional", Required = true },
            new CheckSpec { Type = "annotation", Resource = "web", Annotation = "HealthCheckAnnotation" },
            new CheckSpec { Type = "annotation", Resource = "web", Annotation = "HealthCheckAnnotation", Present = false },
            new CheckSpec { Type = "annotation", Resource = "web", Annotation = "ResourceCommandAnnotation", Present = false });

        Assert.Equal([true, false, true, false, true, false, true], results.Select(r => r.Passed));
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
        string? key = null;
        using var client = new HttpClient(new Stub(async request =>
        {
            method = request.Method;
            body = request.Content is null ? null : await request.Content.ReadAsStringAsync();
            key = request.Headers.TryGetValues("Idempotency-Key", out var keys) ? keys.Single() : null;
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
            RequestHeaders = new() { ["Idempotency-Key"] = "order-1" },
        }, default);
        Assert.Null(ok);
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal("{\"name\":\"Mug\"}", body);
        Assert.Equal("order-1", key);

        Assert.Equal("POST /products on 'api': the value at /0/price didn't match.",
            await CheckRunner.RequestAsync(client, new CheckSpec { Resource = "api", Method = "POST", Path = "/products", Json = new() { ["/0/price"] = "10" } }, default));
        Assert.Contains("nothing at /5/name",
            await CheckRunner.RequestAsync(client, new CheckSpec { Resource = "api", Path = "/products", Json = new() { ["/5/name"] = "Mug" } }, default));
        Assert.Contains("no 'X-Cache' response header",
            await CheckRunner.RequestAsync(client, new CheckSpec { Resource = "api", Path = "/products", Headers = new() { ["X-Cache"] = "" } }, default));
        Assert.Contains("contained text it shouldn't",
            await CheckRunner.RequestAsync(client, new CheckSpec { Resource = "api", Path = "/products", NotContains = "mug" }, default));
    }

    sealed class Stub(Func<HttpRequestMessage, Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => handle(request);
    }

    [Fact]
    public async Task NotWaitingRulesOutEveryKindOfWait()
    {
        var results = await Evaluate(b =>
        {
            var cache = b.AddRedis("cache");
            var db = b.AddRedis("db");
            b.AddContainer("web", "nginx").WaitForCompletion(cache).WaitForStart(db);
        },
            new CheckSpec { Id = "cache", Type = "waitsFor", From = "web", To = "cache", Present = false },
            new CheckSpec { Id = "db", Type = "waitsFor", From = "web", To = "db", Present = false },
            new CheckSpec { Id = "completion", Type = "waitsFor", From = "web", To = "cache", Kind = "completion" });

        Assert.Contains("WaitForCompletion", results.Single(r => r.Id == "cache").Message);
        Assert.Contains("WaitForStart", results.Single(r => r.Id == "db").Message);
        Assert.True(results.Single(r => r.Id == "completion").Passed);
    }

    [Fact]
    public async Task VolumesHaveToBeNamedAndWritable()
    {
        var results = await Evaluate(b =>
        {
            b.AddContainer("named", "postgres").WithVolume("data", "/var/lib/postgresql");
            b.AddContainer("anonymous", "postgres").WithVolume("/var/lib/postgresql");
            b.AddContainer("readonly", "postgres").WithVolume("data", "/var/lib/postgresql", isReadOnly: true);
        },
            new CheckSpec { Id = "named", Type = "volume", Resource = "named", Path = "/var/lib/postgresql" },
            new CheckSpec { Id = "anonymous", Type = "volume", Resource = "anonymous", Path = "/var/lib/postgresql" },
            new CheckSpec { Id = "readonly", Type = "volume", Resource = "readonly", Path = "/var/lib/postgresql" });

        Assert.True(results.Single(r => r.Id == "named").Passed);
        Assert.Contains("has no name", results.Single(r => r.Id == "anonymous").Message);
        Assert.Contains("read-only", results.Single(r => r.Id == "readonly").Message);
    }

    [Fact]
    public async Task EndpointPortZeroMeansNoFixedPort()
    {
        var results = await Evaluate(b =>
        {
            b.AddContainer("dynamic", "nginx").WithHttpEndpoint(targetPort: 80);
            b.AddContainer("fixed", "nginx").WithHttpEndpoint(port: 8025, targetPort: 80);
        },
            new CheckSpec { Id = "dynamic", Type = "endpoint", Resource = "dynamic", Scheme = "http", Port = 0 },
            new CheckSpec { Id = "fixed", Type = "endpoint", Resource = "fixed", Scheme = "http", Port = 0 });

        Assert.True(results.Single(r => r.Id == "dynamic").Passed);
        Assert.False(results.Single(r => r.Id == "fixed").Passed);
    }

    [Theory]
    [InlineData("[5, 1]", "[5,1]", true)]
    [InlineData("12.50", "12.5", true)]
    [InlineData("\"12.5\"", "12.5", true)]
    [InlineData("12.5", "\"12.5\"", false)]
    [InlineData("\"[5,1]\"", "[5, 1]", false)]
    [InlineData("{\"a\":1,\"b\":2}", "{\"b\":2,\"a\":1}", true)]
    public void JsonValuesCompareAsJson(string found, string want, bool matches)
    {
        // A JSON string matches the expected text exactly; anything else is compared as JSON.
        Assert.Equal(matches, CheckRunner.JsonMatches(System.Text.Json.JsonDocument.Parse(found).RootElement, want));
    }

    [Fact]
    public async Task SlowResponsesFailMaxSeconds()
    {
        using var client = new HttpClient(new Stub(async _ =>
        {
            await Task.Delay(300);
            return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable);
        })) { BaseAddress = new Uri("http://api") };

        Assert.Null(await CheckRunner.RequestAsync(client, new CheckSpec { Resource = "api", Path = "/q", Status = 503, MaxSeconds = 2 }, default));
        Assert.Contains("expected at most 0.1s",
            await CheckRunner.RequestAsync(client, new CheckSpec { Resource = "api", Path = "/q", Status = 503, MaxSeconds = 0.1 }, default));
    }

    [Fact]
    public async Task GradingMessagesDontPrintEnvOrResponseValues()
    {
        const string secret = "sentinel-secret-246193";
        var env = await Evaluate(b => b.AddContainer("web", "nginx").WithEnvironment("SECRET", secret),
            new CheckSpec { Type = "env", Resource = "web", Variable = "SECRET", Value = "no" });
        Assert.DoesNotContain(secret, env.Single().Message);
        using var client = new HttpClient(new Stub(_ =>
        {
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent($"{{\"secret\":\"{secret}\"}}") };
            response.Headers.Add("X-Example", secret);
            return Task.FromResult(response);
        })) { BaseAddress = new Uri("http://api") };
        foreach (var check in new CheckSpec[]
        {
            new() { Status = 404 },
            new() { Json = new() { ["/secret"] = "no" } },
            new() { Headers = new() { ["X-Example"] = "no" } },
            new() { NotContains = secret },
        })
        {
            var failure = await CheckRunner.RequestAsync(client, check, default);
            Assert.NotNull(failure);
            Assert.DoesNotContain(secret, failure);
        }
    }

    [Fact]
    public async Task HttpPollingDoesNotAcceptALateSuccess()
    {
        var attempts = 0;
        using var client = new HttpClient(new Stub(async _ =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable);
            }
            await Task.Delay(750);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        })) { BaseAddress = new Uri("http://api") };
        var failure = await CheckRunner.PollHttpAsync(client, new() { Resource = "api", Within = 1 }, default);
        Assert.NotNull(failure);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task NegativeCheckCannotPassWhenItsEvaluatorThrows()
    {
        var results = await Evaluate(b => b.AddContainer("web", "nginx")
                .WithEnvironment((EnvironmentCallbackContext _) => throw new InvalidOperationException("sentinel")),
            new CheckSpec { Type = "env", Resource = "web", Variable = "SECRET", Present = false });
        Assert.False(results.Single().Passed);
        Assert.DoesNotContain("sentinel", results.Single().Message);
    }

    [Fact]
    public async Task RuntimeChecksSkipAfterModelFailure()
    {
        var results = await Evaluate(_ => { },
            new CheckSpec { Type = "resource", Resource = "missing" },
            new CheckSpec { Type = "http", Resource = "web" });
        Assert.False(results[1].Passed);
        Assert.True(results[1].Skipped);
        Assert.Equal("Skipped: fix the model checks first", results[1].Message);
    }

    [Fact]
    public async Task VerifySkipsRuntimeWhenANegativeModelCheckFails()
    {
        var builder = DistributedApplicationTestingBuilder.Create([], (o, _) => o.AssemblyName = typeof(AssertionsTests).Assembly.GetName().Name);
        var worker = builder.AddContainer("worker", "nginx");
        builder.AddContainer("web", "nginx").WaitForCompletion(worker);
        var results = await CheckRunner.EvaluateAsync(builder, new()
        {
            Verify = true,
            Checks = [
                new() { Id = "no-wait", Type = "waitsFor", From = "web", To = "worker", Present = false },
                new() { Id = "http", Type = "http", Resource = "web" },
            ],
        });
        Assert.False(results[0].Passed);
        Assert.True(results[1].Skipped);
        var grade = new GradeReport("c", [
            new("builds", "Build", true, null, null),
            .. results.Select(r => new tool::AspireAcademy.Grader.Runner.CheckResult(r.Id, r.Name, r.Passed, r.Message, r.Hint) { Skipped = r.Skipped }),
        ]);
        Assert.True(new Verifier.Outcome("c", "wrong", false, grade, ["no-wait"]).Ok);
        Assert.False(new Verifier.Outcome("c", "wrong", false, grade, ["no-wait", "http"]).Ok);
    }

    [Fact]
    public void ProjectOnlyModelsDoNotNeedDocker()
    {
        var model = new DistributedApplicationModel([new ProjectResource("web")]);
        Assert.False(CheckRunner.NeedsContainerRuntime(model, CheckModes.Run));
        Assert.True(CheckRunner.NeedsContainerRuntime(model, CheckModes.Deploy));
        Assert.True(CheckRunner.NeedsContainerRuntime(new DistributedApplicationModel([new ContainerResource("cache")]), CheckModes.Run));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task PostRetriesRequireExplicitOptIn(bool retry, int expectedAttempts)
    {
        var attempts = 0;
        using var client = new HttpClient(new Stub(_ => Task.FromResult(new HttpResponseMessage(
            ++attempts == 1 ? System.Net.HttpStatusCode.ServiceUnavailable : System.Net.HttpStatusCode.OK)))) { BaseAddress = new Uri("http://api") };
        await CheckRunner.PollHttpAsync(client, new() { Method = "POST", Within = 2, RetryUnsafe = retry }, default);
        Assert.Equal(expectedAttempts, attempts);
    }

    [Fact]
    public async Task HttpRejectsAStreamingBodyOverTheLimit()
    {
        using var content = new StreamContent(new MemoryStream(new byte[2 * 1024 * 1024 + 1]));
        using var client = new HttpClient(new Stub(_ => Task.FromResult(new HttpResponseMessage { Content = content })))
        { BaseAddress = new Uri("http://api") };
        Assert.Contains("larger than 2 MiB", await CheckRunner.RequestAsync(client, new(), default));
    }

    [Fact]
    public async Task InvokeWaitForRunningUsesTheCommandDeadline()
    {
        var builder = DistributedApplicationTestingBuilder.Create([], (o, _) => o.AssemblyName = typeof(AssertionsTests).Assembly.GetName().Name);
        var resource = builder.AddContainer("worker", "nginx").Resource;
        await using var app = await builder.BuildAsync();
        var result = await CheckRunner.InvokeAsync(app, resource, new() { Command = "resource-stop", Within = 0 }, default)
            .WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Contains("grading deadline", result);
    }

    [Fact]
    public async Task RuntimeFailureReportsTheAspireReasonAndExitCode()
    {
        var builder = DistributedApplicationTestingBuilder.Create([], (o, _) => o.AssemblyName = typeof(AssertionsTests).Assembly.GetName().Name);
        builder.Services.Configure<ResourceNotificationServiceOptions>(o => o.DefaultWaitBehavior = WaitBehavior.StopOnResourceUnavailable);
        var install = builder.AddExecutable("storefront-install", "npm", ".", "install");
        var storefront = builder.AddExecutable("storefront", "npm", ".", "run", "dev").WaitForCompletion(install).Resource;
        await using var app = await builder.BuildAsync();
        await app.ResourceNotifications.PublishUpdateAsync(install.Resource, snapshot => snapshot with
        {
            State = new ResourceStateSnapshot(KnownResourceStates.Exited, KnownResourceStateStyles.Error),
            ExitCode = 1,
        });
        await app.ResourceNotifications.PublishUpdateAsync(storefront, snapshot => snapshot with
        {
            State = new ResourceStateSnapshot(KnownResourceStates.Exited, KnownResourceStateStyles.Error),
            ExitCode = 17,
        });

        var result = await CheckRunner.EvaluateRuntimeAsync(new() { Type = "http", Resource = "storefront" }, app,
            app.Services.GetRequiredService<DistributedApplicationModel>(), [], default)
            .WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(result.Passed);
        Assert.True(result.InfrastructureFailure);
        Assert.Contains("failed to start", result.Message);
        Assert.Contains("Process exit code: 17", result.Message);
        Assert.Contains("'storefront-install' exited with code 1", result.Message);
    }

    [Fact]
    public async Task QuickChecksEvaluateTheModelWithoutStartingTheApp()
    {
        var builder = DistributedApplicationTestingBuilder.Create([], (options, _) =>
        {
            options.AssemblyName = typeof(AssertionsTests).Assembly.GetName().Name;
            options.DisableDashboard = true;
        });
        builder.AddContainer("web", "nginx");
        var report = new RunnerReport();
        await CheckRunner.EvaluateAsync(builder, new()
        {
            Quick = true,
            Checks = [new() { Type = "resource", Resource = "web" }, new() { Type = "http", Resource = "web" }],
        }, report);
        Assert.True(report.Results[0].Passed);
        Assert.True(report.Results[1].Skipped);
        Assert.Equal(TimeSpan.Zero, report.Start);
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

        var cache = model.Resources.Single(r => r.Name == "cache");
        var source = cache.Annotations.OfType<ContainerMountAnnotation>().Single(m => m.Type == ContainerMountType.BindMount).Source;
        var scratch = Path.GetFullPath($".aa-mount-test-{Guid.NewGuid():N}");
        try
        {
            var oldVolume = cache.Annotations.OfType<ContainerMountAnnotation>().Single(m => m.Type == ContainerMountType.Volume);
            var volumes = CheckRunner.IsolateFromLearnerData(model, scratch);
            Assert.Equal(ContainerLifetime.Session, Assert.Single(cache.Annotations.OfType<ContainerLifetimeAnnotation>()).Lifetime);
            var mount = Assert.Single(cache.Annotations.OfType<ContainerMountAnnotation>(), m => m.Type == ContainerMountType.BindMount);
            var volume = Assert.Single(cache.Annotations.OfType<ContainerMountAnnotation>(), m => m.Type == ContainerMountType.Volume);
            Assert.NotEqual(oldVolume.Source, volume.Source);
            Assert.Equal(oldVolume.Target, volume.Target);
            Assert.Equal(Assert.Single(volumes), volume.Source);
            Assert.NotEqual(source, mount.Source);
            Assert.StartsWith(scratch, mount.Source);
        }
        finally
        {
            Directory.Delete(scratch, true);
        }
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
    public async Task InvokeRunsTheCallbackAndReportsItsFailure()
    {
        var builder = DistributedApplicationTestingBuilder.Create([], (options, _) =>
        {
            options.AssemblyName = typeof(AssertionsTests).Assembly.GetName().Name;
            options.DisableDashboard = true;
        });
        var service = builder.AddContainer("web", "nginx")
            .WithCommand("flush", "Flush", _ => Task.FromResult(CommandResults.Failure("Store is read-only.")));
        await using var app = await builder.BuildAsync();

        Assert.Equal("Store is read-only.",
            await CheckRunner.InvokeAsync(app, service.Resource, new() { Command = "flush" }, default));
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

    [Fact]
    public async Task PublishWaitsForDeploymentPreparation()
    {
        var prepared = false;
        var published = false;
        var results = await Evaluate(CheckModes.Publish, builder =>
        {
            builder.Pipeline.AddStep("prepare-targets", async _ =>
            {
                await Task.Delay(50);
                prepared = true;
            }, requiredBy: "before-start");
            builder.Pipeline.AddStep("publish-services", _ =>
            {
                Assert.True(prepared);
                published = true;
                return Task.CompletedTask;
            }, requiredBy: "publish");
        }, new CheckSpec { Id = "missing", Type = "artifact", Path = "unexpected.yaml", Present = false });

        Assert.True(published, string.Join("; ", results.Select(r => r.Message)));
        Assert.True(Assert.Single(results).Passed);
    }

    [Theory]
    [InlineData("Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3, Duration: 2 s - Bazaar.Tests.dll (net10.0)", 0, 3)]
    [InlineData("Failed!  - Failed:     1, Passed:     2, Skipped:     0, Total:     3", 1, 2)]
    [InlineData("Build FAILED.", 0, 0)]
    public void ParsesTestSummaries(string output, int failed, int passed) =>
        Assert.Equal((failed, passed), TestCheck.ParseSummary(output));

    [Fact]
    public async Task TracesRequireTheSameTraceAcrossResources()
    {
        await using var capture = new TraceCapture();
        capture.AddExport(Export("web", "incoming /orders", 1));
        capture.AddExport(Export("worker", "consume order", 2));
        var check = new CheckSpec
        {
            Resource = "web", Span = "/orders", Resources = ["web", "worker"], Within = 0,
            Attributes = new() { ["http.request.method"] = "POST", ["tenant"] = "" },
        };
        var mismatch = await capture.CheckAsync(check, default);
        Assert.Contains("worker: consume order", mismatch);
        Assert.DoesNotContain("sentinel", mismatch);
        capture.AddExport(Export("worker", "consume order", 1));
        Assert.Null(await capture.CheckAsync(check, default));
        check.Count = 2;
        Assert.Contains("observed 1", await capture.CheckAsync(check, default));
        check.Count = 1;
        Assert.Null(await capture.CheckAsync(check, default));
        check.AbsentAttributes = ["tenant"];
        var forbidden = await capture.CheckAsync(check, default);
        Assert.Contains("forbidden attributes: tenant", forbidden);
        Assert.DoesNotContain("sentinel", forbidden);
        check.Count = null;
        check.AbsentAttributes = null;
        check.Attributes["tenant"] = "other";
        Assert.Contains("unmatched attributes: tenant", await capture.CheckAsync(check, default));

        capture.AddLogs(Pack((1, Pack((1, Pack((1, Attribute("service.name", "worker")))),
            (2, Pack((2, Pack((5, Pack((1, Text("sentinel body")))), (9, Enumerable.Repeat((byte)2, 16).ToArray()), (12, Text("OrderProcessed"))))))))));
        var log = new CheckSpec { Type = "log", Resource = "worker", Contains = "sentinel body", InTraceWith = ["web", "worker"], Within = 0 };
        var notCorrelated = await capture.CheckAsync(log, default);
        Assert.Contains("worker: OrderProcessed", notCorrelated);
        Assert.DoesNotContain("sentinel body", notCorrelated);
        log.InTraceWith = ["worker"];
        Assert.Null(await capture.CheckAsync(log, default));

        static byte[] Export(string resource, string span, byte traceId) => Pack((1, Pack(
            (1, Pack((1, Attribute("service.name", resource)), (1, Attribute("tenant", "sentinel")))),
            (2, Pack((2, Pack((1, Enumerable.Repeat(traceId, 16).ToArray()), (5, Text(span)), (9, Attribute("http.request.method", "POST")))))))));
        static byte[] Attribute(string key, string value) => Pack((1, Text(key)), (2, Pack((1, Text(value)))));
        static byte[] Text(string value) => System.Text.Encoding.UTF8.GetBytes(value);
        static byte[] Pack(params (int Number, byte[] Content)[] fields)
        {
            using var stream = new MemoryStream();
            using var output = new CodedOutputStream(stream, leaveOpen: true);
            foreach (var (number, content) in fields)
            {
                output.WriteTag(number, WireFormat.WireType.LengthDelimited);
                output.WriteBytes(ByteString.CopyFrom(content));
            }

            output.Flush();
            return stream.ToArray();
        }
    }

    [Fact]
    public async Task OtlpRejectsUnauthenticatedSignals()
    {
        await using var capture = new TraceCapture();
        var resource = new ProjectResource("api");
        await capture.StartAsync(new DistributedApplicationModel([resource]), default);
        Assert.True(System.Net.IPAddress.IsLoopback(System.Net.IPAddress.Parse(capture.Endpoint!.Host)));
        using var client = new HttpClient { BaseAddress = capture.Endpoint };
        var variables = new Dictionary<string, object>();
        await resource.Annotations.OfType<EnvironmentCallbackAnnotation>().Single().Callback(
            new EnvironmentCallbackContext(new DistributedApplicationExecutionContext(DistributedApplicationOperation.Run), resource, variables));
        foreach (var signal in new[] { "traces", "logs", "metrics" })
        {
            using var response = await client.PostAsync($"/v1/{signal}", new ByteArrayContent([]));
            Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);

            var header = Assert.IsType<string>(variables[$"OTEL_EXPORTER_OTLP_{signal.ToUpperInvariant()}_HEADERS"]).Split('=', 2);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/v1/{signal}") { Content = new ByteArrayContent([]) };
            request.Headers.Add(header[0], header[1]);
            using var authenticated = await client.SendAsync(request);
            Assert.Equal(System.Net.HttpStatusCode.OK, authenticated.StatusCode);
        }
    }

    [Fact]
    public void PipelineDiagnosticsKeepStepNamesAndRedactSecrets()
    {
        var ex = new AggregateException(new InvalidOperationException("Step 'build-web' failed.", new IOException("Registry timeout token=abc123")));
        var diagnostic = ArtifactChecks.DescribeFailure(ex, ["abc123"]);
        Assert.Contains("build-web", diagnostic);
        Assert.Contains("Registry timeout", diagnostic);
        Assert.DoesNotContain("abc123", diagnostic);
    }

    [Fact]
    public void FailedComposeCleanupPreservesRecoveryInputs()
    {
        var root = Path.GetFullPath($".aa compose {Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, ".env.Development"), "PORT=8080");
            var report = new RunnerReport();
            ArtifactChecks.RecordComposeCleanupFailure(report, root, "academy-test", "Development", Path.Combine(root, "docker-compose.yaml"));
            Assert.True(report.PreserveScratch);
            Assert.Contains($"--env-file '{Path.Combine(root, ".env.Development")}' down -v --rmi local", Assert.Single(report.Results).Message);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ArtifactChecksCompareYamlAndCanRequireAnAbsentPointer()
    {
        var root = Path.GetFullPath($".aa-artifact-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "docker-compose.yaml"), "services:\n  web:\n    ports: [80, 443]\n    first: '80'\n");
            var check = new CheckSpec { Path = "docker-compose.yaml", Yaml = new() { ["/services/web/ports"] = "[80,443]" } };
            Assert.Null(ArtifactChecks.CheckFile(check, root));
            check.Present = false;
            Assert.NotNull(ArtifactChecks.CheckFile(check, root));
            check.Yaml = new() { ["/services/api"] = "" };
            Assert.Null(ArtifactChecks.CheckFile(check, root));
            check.Path = "../outside.yaml";
            Assert.NotNull(ArtifactChecks.CheckFile(check, root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("""[{"Publishers":[{"PublishedPort":52011},{"PublishedPort":52011}]}]""", 52011)]
    [InlineData("""{"Publishers":[{"PublishedPort":52011}]}""", 52011)]
    [InlineData("""{"Publishers":[{"PublishedPort":52011},{"PublishedPort":52012}]}""", null)]
    [InlineData("""{"Publishers":[{"PublishedPort":0}]}""", null)]
    public void DeployPortDiscoveryRequiresAnUnambiguousHostPort(string composeJson, int? port) =>
        Assert.Equal(port, ArtifactChecks.SinglePublishedPort(composeJson));

    [Fact]
    public void DeployPortDiscoveryMatchesTheRequestedContainerPort()
    {
        const string publishers = """{"Publishers":[{"PublishedPort":52011,"TargetPort":8080},{"PublishedPort":52012,"TargetPort":8081}]}""";
        Assert.Equal(52012, ArtifactChecks.SinglePublishedPort(publishers, 8081));
        Assert.Null(ArtifactChecks.SinglePublishedPort(publishers, 8082));
    }

    [Theory]
    [InlineData("Assert.Equal() Failure", "at Bazaar.Tests.Contract.GetProduct()", true)]
    [InlineData("fixture type BazaarFixture threw", "at Bazaar.Tests.Contract.GetProduct()", false)]
    [InlineData("startup failed", "at BazaarFixture.InitializeAsync()", false)]
    [InlineData("System.Net.Http.HttpRequestException: connection reset", "at Bazaar.Tests.Contract.GetProduct()", false)]
    public void MutantsMustFailInTheTestBody(string error, string stack, bool expected) =>
        Assert.Equal(expected, TestCheck.IsTestBodyFailure(new("GetProduct", "Failed", error, stack, "Bazaar.Tests.Contract.GetProduct")));

    [Fact]
    public async Task UnknownTypeFails()
    {
        var results = await Evaluate(_ => { }, new CheckSpec { Id = "x", Type = "nope" });
        Assert.False(results.Single().Passed);
    }
}
