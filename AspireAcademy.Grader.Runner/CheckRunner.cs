using System.Text.Json;
using System.Diagnostics;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Aspire.Hosting.Pipelines;

namespace AspireAcademy.Grader.Runner;

// Loads the learner's AppHost through Aspire.Hosting.Testing and evaluates the checks.
public static class CheckRunner
{
    const string ComposeRuntime = "docker";

    public static async Task<int> RunAsync(Type appHostEntryPoint, string requestPath, string resultsPath)
    {
        var request = JsonSerializer.Deserialize<CheckRequest>(await File.ReadAllTextAsync(requestPath), RunnerJson.Options)
            ?? throw new InvalidOperationException("Empty check request.");

        using var cancel = new CancellationTokenSource();
        using var quit = new CancellationTokenSource();
        Console.CancelKeyPress += Cancel;
        var watcher = WatchCancellationAsync(request.CancellationPath, cancel, quit.Token);
        try
        {
            var clock = Stopwatch.StartNew();
            var builder = await DistributedApplicationTestingBuilder.CreateAsync(
                appHostEntryPoint,
                ArgsFor(request),
                (options, _) => options.DisableDashboard = true,
                cancel.Token);
            builder.Services.AddLogging(logging => logging.ClearProviders());
            // Results are ready once checks finish; DCP still stops the learner's processes after the runner exits.
            builder.Configuration["DcpPublisher:WaitForResourceCleanup"] = "false";
            var builderTime = clock.Elapsed;

            var report = new RunnerReport();
            try { await EvaluateAsync(builder, request, report, cancel.Token); }
            finally
            {
                report.Model += builderTime;
                await File.WriteAllTextAsync(resultsPath, JsonSerializer.Serialize(report, RunnerJson.Options));
            }
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= Cancel;
            await quit.CancelAsync();
            await watcher;
        }

        void Cancel(object? sender, ConsoleCancelEventArgs args)
        {
            args.Cancel = true;
            _ = cancel.CancelAsync();
        }
    }

    static async Task WatchCancellationAsync(string? path, CancellationTokenSource cancel, CancellationToken quit)
    {
        if (path is null)
        {
            return;
        }
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
        try
        {
            while (await timer.WaitForNextTickAsync(quit))
            {
                if (File.Exists(path))
                {
                    await cancel.CancelAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (quit.IsCancellationRequested)
        {
        }
    }

    public static string[] ArgsFor(CheckRequest request)
    {
        var args = request.Parameters.Select(p => $"Parameters:{p.Key}={p.Value}").ToList();
        if (request.Mode is CheckModes.Publish or CheckModes.Deploy)
        {
            args.AddRange(["--operation", "publish"]);
        }
        return [.. args];
    }

    public static async Task<List<CheckResult>> EvaluateAsync(IDistributedApplicationTestingBuilder builder, CheckRequest request, RunnerReport? report = null, CancellationToken ct = default)
    {
        report ??= new();
        var results = report.Results;
        var modelClock = Stopwatch.StartNew();
        var invalid = request.Checks.Where(c => !CheckTypes.All.Contains(c.Type)).ToList();
        if (invalid.Count > 0)
        {
            results.AddRange(invalid.Select(c => Assertions.Result(c, $"Unknown check type '{c.Type}'.")));
            return results;
        }
        var scratch = Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("ASPIRE_ACADEMY_WORK_ROOT") ?? Path.GetTempPath(),
            $"aspire-academy-run-{Guid.NewGuid():N}"));
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(scratch);
        }
        else
        {
            Directory.CreateDirectory(scratch, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        try
        {
            await ExecuteAsync(builder, request, report, scratch, modelClock, ct);
        }
        finally
        {
            if (!report.PreserveScratch && Directory.Exists(scratch))
            {
                Directory.Delete(scratch, recursive: true);
            }
        }
        return results;
    }

    static async Task ExecuteAsync(IDistributedApplicationTestingBuilder builder, CheckRequest request, RunnerReport report, string scratch, Stopwatch modelClock, CancellationToken ct)
    {
        var output = Path.Combine(scratch, "output");
        var deploy = request.Mode == CheckModes.Deploy;
        var artifacts = request.Checks.Where(c => c.Type == CheckTypes.Artifact).ToList();
        var runtimeChecks = request.Checks.Where(c => c.IsRuntime).ToList();
        var pipeline = !request.Quick && (deploy || (request.Mode == CheckModes.Publish && artifacts.Count > 0));
        var deploymentId = Guid.NewGuid().ToString("N")[..8];
        if (pipeline)
        {
            // Let Aspire prepare deployment targets during startup, but run the publish pipeline only once below.
            builder.Configuration["Pipeline:ListSteps"] = "true";
            builder.Configuration["AppHost:PathSha256"] = deploymentId;
            builder.Configuration["AppHost:DeploymentStatePathSha256"] = deploymentId;
            builder.Configuration["AppHost:LegacyDeploymentStatePathSha256"] = "";
            builder.Configuration["ASPIRE_HOME"] = Path.Combine(scratch, "aspire");
            if (deploy)
            {
                // Aspire's resolver also passes this runtime to SDK publish as /p:LocalRegistry=Docker.
                builder.Configuration["DcpPublisher:ContainerRuntime"] = ComposeRuntime;
            }
            builder.Services.PostConfigure<PipelineOptions>(options =>
            {
                options.OutputPath = output;
                options.Step = deploy ? "deploy" : "publish";
                options.ClearCache = true;
                options.SkipConfirmation = true;
            });
        }
        // The testing factory resumes the learner's entry point as soon as the model is built.
        // Keep its Run() from reaching the host until model checks and grading overrides are ready.
        var startAllowed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        builder.Eventing.Subscribe<BeforeStartEvent>((_, token) => startAllowed.Task.WaitAsync(token));
        await using var traces = new TraceCapture();
        await using var app = await builder.BuildAsync(ct);
        try
        {
            await EvaluateBuiltAsync(app, request, report, scratch, modelClock, ct, output, deploy, artifacts, runtimeChecks, pipeline, deploymentId, startAllowed, traces);
        }
        finally
        {
            startAllowed.TrySetCanceled();
        }
    }

    static async Task EvaluateBuiltAsync(DistributedApplication app, CheckRequest request, RunnerReport report, string scratch, Stopwatch modelClock,
        CancellationToken ct, string output, bool deploy, List<CheckSpec> artifacts, List<CheckSpec> runtimeChecks, bool pipeline, string deploymentId,
        TaskCompletionSource startAllowed, TraceCapture traces)
    {
        var results = report.Results;
        var model = app.Services.GetRequiredService<DistributedApplicationModel>();
        var executionContext = app.Services.GetRequiredService<DistributedApplicationExecutionContext>();

        foreach (var check in request.Checks.Where(c => !c.IsRuntime && c.Type != CheckTypes.Artifact))
        {
            ct.ThrowIfCancellationRequested();
            results.Add(await Assertions.EvaluateAsync(check, model, executionContext, app.Services));
        }

        report.Model = modelClock.Elapsed;
        var modelFailed = results.Any(r => !r.Passed);
        if (request.Quick || request.Mode != CheckModes.Publish && modelFailed)
        {
            results.AddRange(artifacts.Concat(runtimeChecks).Select(c => Assertions.Skip(c, request.Quick
                ? "Skipped: quick check runs only model checks"
                : "Skipped: fix the model checks first")));
            return;
        }
        if (artifacts.Count > 0 && !pipeline)
        {
            results.AddRange(artifacts.Select(c => Assertions.Result(c, "Artifact checks need publish or deploy mode.")));
        }
        if (runtimeChecks.Count > 0 && request.Mode == CheckModes.Publish)
        {
            results.AddRange(runtimeChecks.Select(c => modelFailed
                ? Assertions.Skip(c, "Skipped: fix the model checks first")
                : Assertions.Result(c, "Runtime checks can't run in publish mode.")));
        }
        if (!pipeline && (runtimeChecks.Count == 0 || request.Mode == CheckModes.Publish))
        {
            return;
        }

        using var startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        startup.CancelAfter(TimeSpan.FromSeconds(request.RuntimeTimeoutSeconds));
        var startClock = Stopwatch.StartNew();
        string? containerRuntime = null;
        if (NeedsContainerRuntime(model, request.Mode))
        {
            (containerRuntime, var failure) = await ProbeContainerRuntimeAsync(deploy, startup.Token);
            if (failure is not null)
            {
                results.Add(new("preflight", "Container runtime", false, failure, null));
                results.AddRange(artifacts.Concat(runtimeChecks).Select(c => Assertions.Skip(c, "Skipped: container runtime is unavailable")));
                report.Start = startClock.Elapsed;
                return;
            }
        }

        if (pipeline)
        {
            string[] images = [];
            if (deploy)
            {
                IsolateFromLearnerData(model, scratch);
                images = ConfigureDeployment(model, deploymentId, app.Services.GetRequiredService<IDistributedApplicationPipeline>());
            }
            startAllowed.TrySetResult();
            await EvaluatePipelineAsync(app, model, executionContext, deploy, deploymentId, output, images, artifacts, deploy ? runtimeChecks : [],
                report, startClock, request.RuntimeTimeoutSeconds, request.Parameters.Values, startup.Token, ct);
            return;
        }

        var volumes = IsolateFromLearnerData(model, scratch);
        try
        {
            await RunChecksAsync();
        }
        finally
        {
            if (startAllowed.Task.IsCompletedSuccessfully && containerRuntime is not null && volumes.Count != 0)
            {
                try
                {
                    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                    await app.StopAsync(stop.Token);
                }
                catch (Exception)
                {
                    // DCP can still be releasing mounts after a stop timeout.
                }
                try
                {
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                    await ArtifactChecks.RemoveVolumesAsync(containerRuntime, scratch, volumes, cleanup.Token);
                }
                catch (Exception)
                {
                    report.Warnings.Add($"Couldn't remove the isolated volumes. Run: {ArtifactChecks.DockerCommand(new[] { "volume", "rm" }.Concat(volumes), containerRuntime)}");
                }
            }
        }

        async Task RunChecksAsync()
        {
            try
            {
                if (runtimeChecks.Any(c => c.Type is CheckTypes.Trace or CheckTypes.Log))
                {
                    await traces.StartAsync(model, startup.Token);
                }
                startAllowed.TrySetResult();
                await app.StartAsync(startup.Token);
            }
            catch (Exception ex)
            {
                results.AddRange(runtimeChecks.Select(c => Assertions.Result(c, $"{StartupFailure(ex)} Run `aspire run` to see its logs.")
                    with { InfrastructureFailure = true }));
                report.Start = startClock.Elapsed;
                return;
            }
            report.Start = startClock.Elapsed;

            var runtimeClock = Stopwatch.StartNew();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(request.RuntimeTimeoutSeconds));
            var secrets = request.Parameters.Values.Concat(ArtifactChecks.ReadEnvironmentSecrets()).ToArray();
            foreach (var check in runtimeChecks)
            {
                ct.ThrowIfCancellationRequested();
                results.Add(check.Type is CheckTypes.Trace or CheckTypes.Log
                    ? Assertions.Result(check, await traces.CheckAsync(check, cts.Token))
                    : await EvaluateRuntimeAsync(check, app, model, secrets, cts.Token));
            }
            report.Runtime = runtimeClock.Elapsed;
        }
    }

    static async Task EvaluatePipelineAsync(DistributedApplication app, DistributedApplicationModel model, DistributedApplicationExecutionContext executionContext,
        bool deploy, string deploymentId, string output, string[] images, List<CheckSpec> artifacts, List<CheckSpec> runtime, RunnerReport report, Stopwatch startClock,
        int runtimeTimeoutSeconds, IEnumerable<string> secrets, CancellationToken startup, CancellationToken ct)
    {
        var environments = model.Resources.OfType<IComputeEnvironmentResource>().ToList();
        var compose = environments.Where(e => e.GetType().FullName == "Aspire.Hosting.Docker.DockerComposeEnvironmentResource").ToList();
        var registries = model.Resources.OfType<IContainerRegistry>()
            .Concat(model.Resources.SelectMany(r => r.Annotations.OfType<ContainerRegistryReferenceAnnotation>()).Select(a => a.Registry));
        if (deploy && (compose.Count != 1 || environments.Count != 1 || registries.Any(r => !string.IsNullOrEmpty(r.Endpoint.Format))))
        {
            report.Results.AddRange(artifacts.Concat(runtime).Select(c => Assertions.Result(c, "Deploy checks need one local Docker Compose environment with no registry pushes.")));
            return;
        }
        string? composeFile = null;
        var envName = app.Services.GetRequiredService<IHostEnvironment>().EnvironmentName;
        var project = deploy ? $"aspire-{compose[0].Name.ToLowerInvariant()}-{deploymentId}" : null;
        try
        {
            await ArtifactChecks.RunPipelineAsync(app, model, executionContext, startup);
            report.Start = startClock.Elapsed;
            var clock = Stopwatch.StartNew();
            using var runtimeDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            runtimeDeadline.CancelAfter(TimeSpan.FromSeconds(runtimeTimeoutSeconds));
            if (deploy)
            {
                composeFile = FindCompose(output);
            }
            foreach (var check in artifacts)
            {
                report.Results.Add(Assertions.Result(check, ArtifactChecks.CheckFile(check, output)));
            }
            foreach (var check in runtime)
            {
                report.Results.Add(Assertions.Result(check, check.Type == CheckTypes.Http && composeFile is not null
                    ? await CheckDeployedHttpAsync(check, model, composeFile, envName, project!, runtimeDeadline.Token)
                    : "Deploy mode supports HTTP checks against published ports."));
            }
            report.Runtime = clock.Elapsed;
        }
        catch (Exception ex)
        {
            report.Start = startClock.Elapsed;
            var details = ArtifactChecks.DescribeFailure(ex, secrets.Concat(ArtifactChecks.ReadEnvironmentSecrets()).Concat(ArtifactChecks.ReadComposeSecrets(output, envName)));
            report.Results.AddRange(artifacts.Concat(runtime).Where(c => !report.Results.Any(r => r.Id == c.Id))
                .Select(c => Assertions.Result(c, $"The {(deploy ? "deploy" : "publish")} pipeline failed ({details}). Run `aspire {(deploy ? "deploy" : "publish")}` for details.")
                    with { InfrastructureFailure = true }));
        }
        finally
        {
            if (deploy)
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                try
                {
                    composeFile ??= FindCompose(output);
                    if (composeFile is not null &&
                        (await ArtifactChecks.ComposeAsync(composeFile, envName, project!, cleanup.Token, "down", "-v", "--rmi", "local")).ExitCode != 0 &&
                        !await ArtifactChecks.IsComposeProjectEmptyAsync(Path.GetDirectoryName(composeFile)!, project!, cleanup.Token))
                    {
                        throw new InvalidOperationException();
                    }
                }
                catch (Exception)
                {
                    ArtifactChecks.RecordComposeCleanupFailure(report, output, project!, envName, composeFile);
                }

                using var imageCleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                try
                {
                    if (images.Length > 0 && await ArtifactChecks.RemoveImagesAsync(output, imageCleanup.Token, images) != 0)
                    {
                        throw new InvalidOperationException();
                    }
                }
                catch (Exception)
                {
                    report.PreserveScratch = true;
                    var command = ArtifactChecks.DockerCommand(new[] { "image", "rm" }.Concat(images));
                    report.Warnings.Add($"Couldn't remove all local grading images. Files preserved at '{output}'. Run: {command}");
                }
            }
        }
    }

    static string? FindCompose(string output) => Directory.Exists(output)
        ? Directory.EnumerateFiles(output, "docker-compose.yaml", SearchOption.AllDirectories).SingleOrDefault()
        : null;

    static string StartupFailure(Exception error)
    {
        for (Exception? ex = error; ex is not null; ex = ex.InnerException)
        {
            if (ex is OperationCanceledException or TimeoutException || ex.Message.Contains("context deadline exceeded", StringComparison.OrdinalIgnoreCase))
            {
                return "The app timed out during startup.";
            }
            if (ex.Message.Contains("copy certificates", StringComparison.OrdinalIgnoreCase))
            {
                return "Aspire couldn't copy the development certificates into a container.";
            }
            if (ex.Message.Contains("only 0 out of", StringComparison.OrdinalIgnoreCase) && ex.Message.Contains("inspected", StringComparison.OrdinalIgnoreCase))
            {
                return "Aspire started a container but couldn't inspect it.";
            }
        }
        return $"The app didn't start ({error.GetType().Name}).";
    }

    static async Task<string?> CheckDeployedHttpAsync(CheckSpec check, DistributedApplicationModel model, string composeFile, string envName, string project, CancellationToken ct)
    {
        var resource = Assertions.Find(model, check.Resource);
        if (resource is null)
        {
            return $"No resource named '{check.Resource}'.";
        }
        var endpoints = resource.Annotations.OfType<EndpointAnnotation>().ToList();
        var endpoint = endpoints.FirstOrDefault(e => check.Endpoint is not null
            ? e.Name == check.Endpoint
            : e.UriScheme == "http" && e.IsExternal);
        if (endpoint is null)
        {
            return $"'{resource.Name}' has no matching published HTTP endpoint.";
        }
        var service = resource.Name.ToLowerInvariant();
        int? hostPort = null;
        using var discovery = CancellationTokenSource.CreateLinkedTokenSource(ct);
        discovery.CancelAfter(TimeSpan.FromSeconds(8));
        var canUseOnlyPublishedPort = endpoint.IsExternal && (endpoint.TargetPort is null or 0 || endpoints.Count(e => e.IsExternal) == 1);
        try
        {
            while (endpoint.TargetPort is > 0 || canUseOnlyPublishedPort)
            {
                var (exit, json) = await ArtifactChecks.ComposeAsync(composeFile, envName, project, discovery.Token, "ps", "--format", "json", service);
                if (exit == 0)
                {
                    if (endpoint.TargetPort is > 0 and var target)
                    {
                        hostPort = ArtifactChecks.SinglePublishedPort(json, target);
                    }
                    if (canUseOnlyPublishedPort)
                    {
                        hostPort ??= ArtifactChecks.SinglePublishedPort(json);
                    }
                    if (hostPort.HasValue)
                    {
                        break;
                    }
                }
                await Task.Delay(TimeSpan.FromMilliseconds(250), discovery.Token);
            }
        }
        catch (OperationCanceledException) when (discovery.IsCancellationRequested)
        {
        }
        if (hostPort is null)
        {
            return $"'{resource.Name}' has no unambiguous published host port for '{endpoint.Name}'.";
        }
        using var client = new HttpClient { BaseAddress = new Uri($"{endpoint.UriScheme}://localhost:{hostPort}"), Timeout = Timeout.InfiniteTimeSpan };
        return await PollHttpAsync(client, check, ct);
    }

    public static bool NeedsContainerRuntime(DistributedApplicationModel model, string mode) =>
        mode == CheckModes.Deploy || (mode == CheckModes.Publish
            ? model.Resources.Any(r => r.RequiresImageBuild())
            : model.Resources.OfType<ContainerResource>().Any());

    static async Task<(string? Runtime, string? Failure)> ProbeContainerRuntimeAsync(bool dockerOnly, CancellationToken ct)
    {
        var runtimes = dockerOnly ? new[] { ComposeRuntime }
            : Environment.GetEnvironmentVariable("ASPIRE_CONTAINER_RUNTIME") switch
            {
                "docker" => ["docker"],
                "podman" => ["podman"],
                _ => ["docker", "podman"],
            };
        var failures = new List<string>();
        foreach (var runtime in runtimes)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                using var process = Process.Start(new ProcessStartInfo(runtime, "info")
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                })!;
                var output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
                var error = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                    await Task.WhenAll(output, error);
                    if (process.ExitCode == 0)
                    {
                        return (runtime, null);
                    }
                    failures.Add($"`{runtime} info` exited with code {process.ExitCode}");
                }
                catch (OperationCanceledException)
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    ct.ThrowIfCancellationRequested();
                    failures.Add($"`{runtime} info` timed out after 15s");
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                failures.Add($"`{runtime} info` could not start");
            }
        }
        return (null, $"{string.Join("; ", failures)}. Start the container runtime and try again.");
    }

    static string ImageName(string deploymentId, IResource resource) => $"aa-{deploymentId}-{resource.Name.ToLowerInvariant()}";

    static string[] ConfigureDeployment(DistributedApplicationModel model, string deploymentId, IDistributedApplicationPipeline pipeline)
    {
        var images = new List<string>();
        foreach (var resource in model.Resources)
        {
            foreach (var fixedName in resource.Annotations.OfType<ContainerNameAnnotation>().ToList())
            {
                resource.Annotations.Remove(fixedName);
            }
            if (!resource.RequiresImageBuild())
            {
                continue;
            }
            var image = ImageName(deploymentId, resource);
            images.Add($"{image}:latest");
#pragma warning disable ASPIREPIPELINES003 // Assign per-grade image names instead of overwriting local project images.
            resource.Annotations.Add(new ContainerBuildOptionsCallbackAnnotation(context =>
            {
                context.LocalImageName = image;
                context.LocalImageTag = "latest";
            }));
            resource.Annotations.Add(new ContainerImagePushOptionsCallbackAnnotation(context =>
            {
                context.Options.RemoteImageName = image;
                context.Options.RemoteImageTag = "latest";
            }));
#pragma warning restore ASPIREPIPELINES003
#pragma warning disable ASPIREPROJECTS001 // Use the same SDK publishing check as Aspire's image builder.
            if (resource.SupportsDotnetProgramPublishing())
#pragma warning restore ASPIREPROJECTS001
            {
                // Aspire 17.0.1's local tag step reads the image annotation, not LocalImageName.
                // Adding it before the build would make Aspire skip building a supposedly prebuilt image.
                pipeline.WithFinalAction($"build-{resource.Name}", _ =>
                {
                    resource.Annotations.Add(new ContainerImageAnnotation { Image = image, Tag = "latest" });
                    return Task.CompletedTask;
                });
            }
            foreach (var build in resource.Annotations.OfType<DockerfileBuildAnnotation>())
            {
                build.ImageName = image;
                build.ImageTag = "latest";
                foreach (var name in new[] { "NUGET_SOURCE", "NPM_CONFIG_REGISTRY" })
                {
                    if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } source)
                    {
                        build.BuildArguments[name] = source;
                    }
                }
            }
        }
        return [.. images];
    }

    // The model checks above already saw the learner's persistent lifetimes and data volumes. For the run, every
    // container is session-scoped and gets fresh storage, so a check never reads data you changed in pgweb, and
    // nothing is left running after it.
    public static List<string> IsolateFromLearnerData(DistributedApplicationModel model, string? scratch = null)
    {
        var volumes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var resource in model.Resources.OfType<ContainerResource>())
        {
            foreach (var lifetime in resource.Annotations.OfType<ContainerLifetimeAnnotation>().ToList())
            {
                resource.Annotations.Remove(lifetime);
            }
            resource.Annotations.Add(new ContainerLifetimeAnnotation { Lifetime = ContainerLifetime.Session });
            foreach (var volume in resource.Annotations.OfType<ContainerMountAnnotation>()
                .Where(m => m.Type == ContainerMountType.Volume && !string.IsNullOrEmpty(m.Source)).ToList())
            {
                resource.Annotations.Remove(volume);
                if (!volumes.TryGetValue(volume.Source!, out var name))
                {
                    volumes.Add(volume.Source!, name = $"aa-{Guid.NewGuid():N}");
                }
                resource.Annotations.Add(new ContainerMountAnnotation(name, volume.Target, volume.Type, volume.IsReadOnly));
            }
            foreach (var mount in resource.Annotations.OfType<ContainerMountAnnotation>().Where(m => m.Type == ContainerMountType.BindMount && !m.IsReadOnly).ToList())
            {
                if (scratch is null)
                {
                    throw new ArgumentNullException(nameof(scratch));
                }
                var replacement = Path.Combine(scratch, "mounts", Guid.NewGuid().ToString("N"));
                if (File.Exists(mount.Source))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(replacement)!);
                    File.Copy(mount.Source, replacement);
                }
                else
                {
                    Directory.CreateDirectory(replacement);
                }
                resource.Annotations.Remove(mount);
                resource.Annotations.Add(new ContainerMountAnnotation(replacement, mount.Target, mount.Type, isReadOnly: false));
            }
        }
        return [.. volumes.Values];
    }

    public static async Task<string?> RequestAsync(HttpClient client, CheckSpec check, CancellationToken ct)
    {
        var method = new HttpMethod((check.Method ?? "GET").ToUpperInvariant());
        var path = check.Path ?? "/";
        var label = $"{method} {path} on '{check.Resource}'";
        using var request = new HttpRequestMessage(method, path);
        if (check.Body is not null)
        {
            request.Content = new StringContent(check.Body, System.Text.Encoding.UTF8, "application/json");
        }
        foreach (var (name, value) in check.RequestHeaders ?? [])
        {
            if (!request.Headers.TryAddWithoutValidation(name, value) && request.Content?.Headers.TryAddWithoutValidation(name, value) != true)
            {
                return $"{label} can't set request header '{name}'.";
            }
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        const int maxResponseBytes = 2 * 1024 * 1024;
        if (response.Content.Headers.ContentLength > maxResponseBytes) return $"{label} returned a body larger than 2 MiB.";
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var received = new MemoryStream();
        var buffer = new byte[8192];
        for (int read; (read = await stream.ReadAsync(buffer, ct)) > 0;)
        {
            if (received.Length + read > maxResponseBytes) return $"{label} returned a body larger than 2 MiB.";
            received.Write(buffer, 0, read);
        }
        received.Position = 0;
        var encoding = response.Content.Headers.ContentType?.CharSet is { Length: > 0 } charset
            ? System.Text.Encoding.GetEncoding(charset.Trim('"'))
            : System.Text.Encoding.UTF8;
        using var reader = new StreamReader(received, encoding, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var body = await reader.ReadToEndAsync(ct);
        if (check.MaxSeconds is { } max && clock.Elapsed.TotalSeconds > max)
        {
            return $"{label} took {clock.Elapsed.TotalSeconds:0.0}s, expected at most {max:0.#}s.";
        }
        var expected = check.Status ?? 200;
        if ((int)response.StatusCode != expected)
        {
            return $"{label} returned {(int)response.StatusCode}, expected {expected}.";
        }
        foreach (var (name, value) in check.Headers ?? [])
        {
            var values = response.Headers.TryGetValues(name, out var h) ? h : response.Content.Headers.TryGetValues(name, out var c) ? c : null;
            if (values is null)
            {
                return $"{label} has no '{name}' response header.";
            }
            if (value.Length > 0 && !values.Any(v => v.Contains(value, StringComparison.OrdinalIgnoreCase)))
            {
                return $"{label} sent '{name}', but its value didn't match.";
            }
        }
        if (check.Contains is not null && !body.Contains(check.Contains, StringComparison.OrdinalIgnoreCase))
        {
            return $"{label} didn't contain the required text.";
        }
        if (check.NotContains is not null && body.Contains(check.NotContains, StringComparison.OrdinalIgnoreCase))
        {
            return $"{label} contained text it shouldn't.";
        }
        if (check.Json is { Count: > 0 })
        {
            try
            {
                using var document = JsonDocument.Parse(body);
                foreach (var (pointer, want) in check.Json)
                {
                    if (Pointer(document.RootElement, pointer) is not { } found)
                    {
                        return $"{label}: the response has nothing at {pointer}.";
                    }
                    if (!JsonMatches(found, want))
                    {
                        return $"{label}: the value at {pointer} didn't match.";
                    }
                }
            }
            catch (JsonException)
            {
                return $"{label} didn't return JSON.";
            }
        }
        return null;
    }

    // A string matches its text exactly. Anything else is compared as JSON, so [5, 1] matches [5,1] and 12.50 matches 12.5,
    // but the string "12.5" never matches the number 12.5.
    public static bool JsonMatches(JsonElement found, string want)
    {
        if (found.ValueKind == JsonValueKind.String)
        {
            return found.GetString() == want;
        }
        try
        {
            return System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(found.GetRawText()), System.Text.Json.Nodes.JsonNode.Parse(want));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // RFC 6901 JSON Pointer, enough for "/0/price" and "/items/2/name".
    public static JsonElement? Pointer(JsonElement root, string pointer)
    {
        var current = root;
        foreach (var raw in pointer.Split('/', StringSplitOptions.None).Skip(1))
        {
            var token = raw.Replace("~1", "/").Replace("~0", "~");
            if (current.ValueKind == JsonValueKind.Array && int.TryParse(token, out var i) && i >= 0 && i < current.GetArrayLength())
            {
                current = current[i];
            }
            else if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(token, out var next))
            {
                current = next;
            }
            else
            {
                return null;
            }
        }
        return current;
    }

    public static async Task<CheckResult> EvaluateRuntimeAsync(CheckSpec check, DistributedApplication app, DistributedApplicationModel model,
        IReadOnlyCollection<string> secrets, CancellationToken ct)
    {
        if (Assertions.Find(model, check.Resource) is not { } resource)
        {
            return Assertions.Result(check, $"No resource named '{check.Resource}'.");
        }
        var stage = "become healthy";
        try
        {
            if (check.Type == CheckTypes.Invoke)
            {
                stage = "run the command";
                return Assertions.Result(check, await InvokeAsync(app, resource, check, ct));
            }
            if (check.Type == CheckTypes.Healthy)
            {
                await app.ResourceNotifications.WaitForResourceHealthyAsync(resource.Name, ct);
                return Assertions.Result(check, null);
            }

            await app.ResourceNotifications.WaitForResourceHealthyAsync(resource.Name, ct);
            stage = "answer the HTTP check";
            using var client = app.CreateHttpClient(check.Resource!, check.Endpoint);
            client.Timeout = Timeout.InfiniteTimeSpan;
            return Assertions.Result(check, await PollHttpAsync(client, check, ct));
        }
        catch (OperationCanceledException)
        {
            return Assertions.Result(check, $"'{check.Resource}' didn't {stage} before the runtime deadline. Check its logs with `aspire run`.");
        }
        catch (Exception ex)
        {
            var details = ArtifactChecks.DescribeFailure(ex, secrets);
            var exitCode = app.ResourceNotifications.TryGetCurrentState(resource.Name, out var current) && current.Snapshot.ExitCode is { } code
                ? $" Process exit code: {code}."
                : "";
            var dependencyFailures = resource.Annotations.OfType<WaitAnnotation>()
                .Select(w => app.ResourceNotifications.TryGetCurrentState(w.Resource.Name, out var state) &&
                    state.Snapshot.ExitCode is { } dependencyExit && dependencyExit != 0
                        ? $" '{w.Resource.Name}' exited with code {dependencyExit}." : null)
                .OfType<string>().Distinct().Take(3);
            return Assertions.Result(check, $"The runtime check couldn't be evaluated while waiting for '{resource.Name}' to {stage} ({details}).{exitCode}{string.Concat(dependencyFailures)} Check its logs with `aspire run`.")
                with { InfrastructureFailure = true };
        }
    }

    public static async Task<string?> PollHttpAsync(HttpClient client, CheckSpec check, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var window = TimeSpan.FromSeconds(check.Within ?? 30);
        var label = $"{check.Method ?? "GET"} {check.Path ?? "/"} on '{check.Resource}'";
        var late = $"{label} didn't answer in time.";
        var failure = late;
        var method = (check.Method ?? "GET").ToUpperInvariant();
        var retry = check.Within.HasValue && (check.RetryUnsafe || method is "GET" or "HEAD" or "OPTIONS" or "TRACE");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(window);
        while (clock.Elapsed < window && !deadline.IsCancellationRequested)
        {
            try
            {
                var result = await RequestAsync(client, check, deadline.Token).WaitAsync(deadline.Token);
                if (clock.Elapsed >= window || deadline.IsCancellationRequested)
                {
                    failure = late;
                    break;
                }
                if (result is null)
                {
                    return null;
                }
                failure = result;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                failure = late;
                break;
            }
            catch (HttpRequestException)
            {
                failure = $"{label} couldn't connect or read the response.";
            }
            if (!retry || clock.Elapsed >= window)
            {
                break;
            }
            var remaining = window - clock.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(500, remaining.TotalMilliseconds)), deadline.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                break;
            }
        }
        ct.ThrowIfCancellationRequested();
        return check.Within is null ? failure : $"{failure} (deadline: {check.Within}s)";
    }

    public static async Task<string?> InvokeAsync(DistributedApplication app, IResource resource, CheckSpec check, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(check.Command))
        {
            return "An invoke check needs a command name.";
        }
        var command = check.Command switch
        {
            "resource-start" => KnownResourceCommands.StartCommand,
            "resource-stop" => KnownResourceCommands.StopCommand,
            "resource-restart" => KnownResourceCommands.RestartCommand,
            _ => check.Command,
        };
        var within = check.Within ?? 30;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(within));
        var requiresReadiness = command == KnownResourceCommands.StartCommand || command == KnownResourceCommands.RestartCommand;
        try
        {
            if (command == KnownResourceCommands.StopCommand || command == KnownResourceCommands.RestartCommand)
            {
                await app.ResourceNotifications.WaitForResourceAsync(resource.Name, KnownResourceStates.Running, deadline.Token);
            }
            var previousStart = command == KnownResourceCommands.RestartCommand &&
                app.ResourceNotifications.TryGetCurrentState(resource.Name, out var previous) ? previous.Snapshot.StartTimeStamp : null;
            var result = await app.Services.GetRequiredService<ResourceCommandService>()
                .ExecuteCommandAsync(resource, command, deadline.Token).WaitAsync(deadline.Token);
            if (!result.Success)
            {
                deadline.Token.ThrowIfCancellationRequested();
                return result.Message ?? $"'{check.Command}' on '{resource.Name}' did not succeed.";
            }
            if (requiresReadiness)
            {
                if (previousStart is { } timestamp)
                {
                    await app.ResourceNotifications.WaitForResourceAsync(resource.Name,
                        e => e.Snapshot.StartTimeStamp > timestamp, deadline.Token);
                }
                await app.ResourceNotifications.WaitForResourceHealthyAsync(resource.Name, deadline.Token);
            }
            deadline.Token.ThrowIfCancellationRequested();
            return null;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            var completion = requiresReadiness ? "complete and become ready" : "complete";
            return $"'{check.Command}' on '{resource.Name}' did not {completion} within the grading deadline ({within}s max).";
        }
    }
}
