using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace AspireAcademy.Tool.Tests;

// Talks to the real `aspire-academy mcp` process over stdio, the way Copilot, Claude Code and Cursor do.
public sealed class McpProtocolTests : IAsyncLifetime
{
    readonly string home = Repo.TempDir();
    // Where the client launches the server. Deliberately not the workspace, like a global MCP config.
    readonly string launchDir = Repo.TempDir();
    readonly string workspace = Path.Combine(Repo.TempDir(), "bazaar");
    McpClient client = null!;

    public async Task InitializeAsync() => client = await StartServerAsync(launchDir);

    Task<McpClient> StartServerAsync(string workingDirectory)
    {
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "aspire-academy",
            Command = "dotnet",
            Arguments = [ToolPath, "mcp"],
            WorkingDirectory = workingDirectory,
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["ASPIRE_ACADEMY_HOME"] = home,
                // Nothing listens here, so a stray sync fails fast instead of reaching learnaspire.dev.
                ["ASPIRE_ACADEMY_API"] = "http://127.0.0.1:9",
                ["DOTNET_CLI_UI_LANGUAGE"] = "en",
            },
        });
        return McpClient.CreateAsync(transport);
    }

    public async Task DisposeAsync() => await client.DisposeAsync();

    // The tool's own build output, not the copy in this test's bin, whose deps.json is the test's.
    // Default layout: AspireAcademy.Tool/bin/<config>/<tfm>. With --artifacts-path: <artifacts>/bin/AspireAcademy.Tool/<config>.
    static string ToolPath
    {
        get
        {
            var testBin = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
            var artifacts = Path.Combine(testBin.Parent!.Parent!.FullName, "AspireAcademy.Tool", testBin.Name, "aspire-academy.dll");
            if (File.Exists(artifacts))
            {
                return artifacts;
            }
            var repo = testBin;
            while (!File.Exists(Path.Combine(repo.FullName, "AspireAcademy.Tool", "AspireAcademy.Tool.csproj")))
            {
                repo = repo.Parent ?? throw new InvalidOperationException("Repo root not found.");
            }
            return Path.Combine(repo.FullName, "AspireAcademy.Tool", "bin", testBin.Parent!.Name, testBin.Name, "aspire-academy.dll");
        }
    }

    async Task<string> CallAsync(string tool, Dictionary<string, object?>? args = null,
        IProgress<ProgressNotificationValue>? progress = null, McpClient? server = null)
    {
        var result = await (server ?? client).CallToolAsync(tool, args, progress);
        Assert.NotEqual(true, result.IsError);
        return string.Join("\n", result.Content.OfType<TextContentBlock>().Select(c => c.Text));
    }

    [Fact]
    public void InitializeReportsServerAndTools()
    {
        Assert.Equal("aspire-academy", client.ServerInfo?.Name);
        Assert.NotNull(client.ServerCapabilities.Tools);
    }

    [Fact]
    public async Task ListsEveryToolWithAnnotations()
    {
        var tools = await client.ListToolsAsync();
        Assert.Equal(
            ["get_current_task", "get_docs_links", "get_hint", "get_progress", "get_task", "list_challenges", "run_check", "start_challenge"],
            tools.Select(t => t.Name).Order());
        foreach (var name in new[] { "get_current_task", "get_docs_links", "get_hint", "get_progress", "get_task", "list_challenges" })
        {
            Assert.True(tools.Single(t => t.Name == name).ProtocolTool.Annotations?.ReadOnlyHint, name);
        }
        Assert.Contains("id", tools.Single(t => t.Name == "start_challenge").JsonSchema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task WithoutAWorkspaceToolsSayHowToStart()
    {
        foreach (var tool in new[] { "get_task", "get_current_task", "get_hint", "get_docs_links", "run_check" })
        {
            Assert.Contains("start_challenge", await CallAsync(tool));
        }
        var task = await CallAsync("get_task");
        Assert.Contains($"Launch folder: {ComparablePath(launchDir)}", ComparablePath(task));
        Assert.Contains("Workspace: none\nCurrent challenge: none", task);
        Assert.Contains("basics-add-apphost", await CallAsync("list_challenges"));
        Assert.Contains("Challenges passed: 0/", await CallAsync("get_progress"));
    }

    [Fact]
    public async Task TutoringFlowFromStartToPass()
    {
        var started = await CallAsync("start_challenge", new() { ["id"] = "basics-add-apphost", ["directory"] = workspace });
        Assert.Contains("Created", started);

        // The server runs in launchDir, so it has to find the workspace start_challenge just made.
        var task = await CallAsync("get_task");
        Assert.Contains($"Workspace: {ComparablePath(workspace)} (last started)", ComparablePath(task));
        Assert.Contains("Current challenge: basics-add-apphost", task);
        Assert.Contains("Add an AppHost", task, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Checks:", task);
        Assert.Contains($"Workspace: {ComparablePath(workspace)} (last started)", ComparablePath(await CallAsync("get_progress")));

        Assert.StartsWith("Hint 1/", await CallAsync("get_hint"));
        Assert.Contains("Hint 2/", await CallAsync("get_hint"));
        Assert.Contains("https://aspire.dev/", await CallAsync("get_docs_links"));

        var failing = await CallAsync("run_check", new() { ["workspace"] = workspace });
        Assert.Contains("FAIL  Has an AppHost project", failing);

        CopyDirectory(Path.Combine(Repo.Curriculum, "tracks", "01-basics", "challenges", "01-add-apphost", "solution"), workspace);
        var quick = await CallAsync("run_check", new() { ["quick"] = true, ["workspace"] = workspace });
        Assert.Contains("don't record a pass", quick);
        Assert.Contains("Challenges passed: 0/", await CallAsync("get_progress"));

        var updates = new List<ProgressNotificationValue>();
        var passing = await CallAsync("run_check", new() { ["workspace"] = workspace }, progress: new SyncProgress(updates.Add));
        Assert.Contains("checks passed. 'basics-add-apphost' is done", passing);
        Assert.Contains(updates, u => u.Message?.Contains(workspace, StringComparison.Ordinal) == true);
        Assert.Contains(updates, u => u.Message?.StartsWith("Building") == true);

        Assert.Contains("Challenges passed: 1/", await CallAsync("get_progress"));
        Assert.Contains("[x] basics-add-apphost", await CallAsync("list_challenges"));
    }

    [Fact]
    public async Task UnknownChallengeIsExplained() =>
        Assert.Contains("Unknown challenge 'nope'", await CallAsync("start_challenge", new() { ["id"] = "nope", ["directory"] = workspace }));

    [Fact]
    public async Task UnknownToolIsAnError()
    {
        var error = await Assert.ThrowsAsync<McpProtocolException>(() => client.CallToolAsync("not_a_tool").AsTask());
        Assert.Contains("not_a_tool", error.Message);
    }

    [Fact]
    public async Task BadArgumentsAreToolErrors()
    {
        Assert.True((await client.CallToolAsync("start_challenge", new Dictionary<string, object?>())).IsError);
        Assert.True((await client.CallToolAsync("get_hint", new Dictionary<string, object?> { ["number"] = "two" })).IsError);
        Assert.True((await client.CallToolAsync("start_challenge", new Dictionary<string, object?>
            { ["id"] = "basics-add-apphost", ["reset"] = true, ["confirm"] = "yes" })).IsError);
    }

    [Fact]
    public async Task ChecksUseTheNewTrackEvenWhenLaunchedInsideTheOldWorkspace()
    {
        await CallAsync("start_challenge", new() { ["id"] = "basics-add-apphost", ["directory"] = workspace });
        await using var inside = await StartServerAsync(workspace);
        var task = await CallAsync("get_task", server: inside);
        Assert.Contains($"Workspace: {ComparablePath(workspace)} (launch folder)", ComparablePath(task));
        Assert.Contains("Current challenge: basics-add-apphost", task);
        Assert.Contains("FAIL  Has an AppHost project", await CallAsync("run_check", server: inside));

        await CallAsync("start_challenge", new() { ["id"] = "config-endpoints" }, server: inside);
        var sibling = Path.Combine(Path.GetDirectoryName(workspace)!, "bazaar-config");
        var invalidProject = Path.Combine(sibling, "Invalid.csproj");
        File.WriteAllText(invalidProject, "<");

        await AssertWorkspaceRequired(inside, sibling);
        var check = await CallAsync("run_check", new() { ["workspace"] = sibling }, server: inside);

        Assert.StartsWith($"Checking 'config-endpoints' in {ComparablePath(sibling)}", ComparablePath(check));
        Assert.Contains(ComparablePath(invalidProject), ComparablePath(check));
    }

    [Fact]
    public async Task LastStartedWorkspaceNeedsAnExplicitPathEvenAfterMcpRestarts()
    {
        await CallAsync("start_challenge", new() { ["id"] = "basics-add-apphost", ["directory"] = workspace });
        await AssertWorkspaceRequired(client, workspace);
        await using var restarted = await StartServerAsync(launchDir);
        Assert.Contains($"Workspace: {ComparablePath(workspace)} (last started)", ComparablePath(await CallAsync("get_task", server: restarted)));
        await AssertWorkspaceRequired(restarted, workspace);

        var relative = await restarted.CallToolAsync("run_check", new Dictionary<string, object?> { ["workspace"] = "bazaar" });
        Assert.True(relative.IsError);
        Assert.Contains("absolute path", Assert.IsType<TextContentBlock>(Assert.Single(relative.Content)).Text);
    }

    static async Task AssertWorkspaceRequired(McpClient server, string path)
    {
        var refused = await server.CallToolAsync("run_check");
        Assert.True(refused.IsError);
        var message = ComparablePath(Assert.IsType<TextContentBlock>(Assert.Single(refused.Content)).Text);
        Assert.Contains($"Workspace: {ComparablePath(path)} (last started)", message);
        Assert.Contains("absolute path as `workspace`", message);
    }

    static string ComparablePath(string path) => path.Replace("/private/var/", "/var/");

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task ResetRequiresConfirmation(bool? confirm)
    {
        await CallAsync("start_challenge", new() { ["id"] = "basics-add-apphost", ["directory"] = workspace });
        var learnerFile = Path.Combine(workspace, "mine.txt");
        File.WriteAllText(learnerFile, "my work");
        var args = new Dictionary<string, object?> { ["id"] = "basics-add-apphost", ["reset"] = true };
        if (confirm.HasValue)
        {
            args["confirm"] = confirm.Value;
        }

        var refused = await client.CallToolAsync("start_challenge", args);
        Assert.True(refused.IsError);
        Assert.Contains("confirm: true", Assert.IsType<TextContentBlock>(Assert.Single(refused.Content)).Text);
        Assert.True(File.Exists(learnerFile));

        args["confirm"] = true;
        var reset = await CallAsync("start_challenge", args);
        var backup = Assert.Single(Directory.GetDirectories(Path.Combine(workspace, ".aspire-academy"), "backup-*"));
        Assert.Contains(ComparablePath(backup), ComparablePath(reset));
        Assert.Equal("my work", File.ReadAllText(Path.Combine(backup, "mine.txt")));
        Assert.False(File.Exists(learnerFile));
    }

    static void CopyDirectory(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    // Progress<T> posts to the thread pool, so it can report after the call returns. This doesn't.
    sealed class SyncProgress(Action<ProgressNotificationValue> report) : IProgress<ProgressNotificationValue>
    {
        public void Report(ProgressNotificationValue value)
        {
            lock (this)
            {
                report(value);
            }
        }
    }
}
