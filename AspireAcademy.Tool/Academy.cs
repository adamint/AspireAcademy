using System.Text;
using System.Text.Json;
using AspireAcademy.Tool.Curriculum;
using AspireAcademy.Tool.Grading;
using AspireAcademy.Tool.Progress;
using AspireAcademy.Tool.Workspace;

namespace AspireAcademy.Tool;

// Everything the CLI and the MCP server can do. Methods return plain text so both can share it.
// rememberLastWorkspace is for the MCP server: AI clients often launch it outside the learner's workspace.
public sealed class Academy(Catalog catalog, string workingDirectory, AcademyApi? api = null, bool rememberLastWorkspace = false, string? academyRoot = null)
{
    readonly AcademyApi api = api ?? AcademyApi.Create();
    string? activeWorkspace;

    public AcademyApi Api => this.api;

    public Catalog Catalog => catalog;

    public string LaunchDirectory => WorkspacePaths.FullPath(workingDirectory);

    public LearnerWorkspace? Workspace => FindWorkspace()?.Workspace;

    public WorkspaceSelection? FindWorkspace()
    {
        var launch = LearnerWorkspace.Find(LaunchDirectory);
        var active = activeWorkspace is { } path ? LearnerWorkspace.At(path) : null;
        if (active is not null)
        {
            var fromLaunch = launch is not null && SameWorkspace(active.Root, launch.Root);
            return new(active, fromLaunch);
        }
        if (launch is not null)
        {
            return new(launch, FromLaunch: true);
        }
        if (rememberLastWorkspace && LocalProgress.Load().LastWorkspace is { } last && LearnerWorkspace.At(last) is { } saved
            && (academyRoot is null || IsWithin(academyRoot, saved.Root)))
        {
            return new(saved, FromLaunch: false);
        }
        return academyRoot is null ? null : NewestTrackWorkspace(academyRoot) is { } newest ? new(newest, FromLaunch: false) : null;
    }

    // Run from the academy root: the track folder the learner used last.
    static LearnerWorkspace? NewestTrackWorkspace(string root)
    {
        if (LocalProgress.Load().LastWorkspace is { } last && IsWithin(root, last) && LearnerWorkspace.At(last) is { } remembered)
        {
            return remembered;
        }
        return Directory.Exists(root)
            ? Directory.EnumerateDirectories(root)
                .Select(dir => Path.Combine(dir, LearnerWorkspace.MarkerFile))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Select(marker => LearnerWorkspace.At(Path.GetDirectoryName(marker)!))
                .FirstOrDefault(w => w is not null)
            : null;
    }

    static bool IsWithin(string root, string path)
    {
        var relative = Path.GetRelativePath(WorkspacePaths.FullPath(root), WorkspacePaths.FullPath(path));
        return relative != ".." && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    static bool SameWorkspace(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(WorkspacePaths.FullPath(left)), Path.TrimEndingDirectorySeparator(WorkspacePaths.FullPath(right)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    public sealed record WorkspaceSelection(LearnerWorkspace Workspace, bool FromLaunch)
    {
        public string Description => $"Workspace: {Workspace.Root} ({(FromLaunch ? "launch folder" : "last started")})";
    }

    public Challenge? CurrentChallenge =>
        Workspace?.ChallengeId is { } id ? catalog.FindChallenge(id) : null;

    public string List()
    {
        var progress = LocalProgress.Load();
        var current = CurrentChallenge?.Id;
        var text = new StringBuilder();
        foreach (var track in catalog.Tracks.Where(t => t.Challenges.Count > 0))
        {
            text.AppendLine($"{track.Order}. {track.Title}");
            foreach (var c in track.Challenges)
            {
                var mark = progress.Passed.ContainsKey(c.Id) ? "[x]" : "[ ]";
                var here = c.Id == current ? "  <- current" : "";
                text.AppendLine($"   {mark} {c.Id,-28} {c.Title} ({c.Xp} XP){here}");
            }
            text.AppendLine();
        }
        text.Append($"Start one with: {Commands.Name} start <id>");
        return text.ToString();
    }

    public (bool Ok, string Message) Start(string? id, string? directory, bool reset)
    {
        var target = directory is null ? null : ResolveDirectory(directory);
        var workspace = target is null ? Workspace : LearnerWorkspace.At(target);
        var challenge = id is null
            ? NextUnfinished(LocalProgress.Load(), workspace ?? Workspace)
            : catalog.FindChallenge(id);
        if (challenge is null)
        {
            return (false, id is null
                ? $"No unfinished challenges. Run `{Commands.Name} list` to pick one to revisit."
                : $"Unknown challenge '{id}'. Run `{Commands.Name} list` to see them.");
        }

        if (workspace is not null && !reset
            && catalog.FindChallenge(workspace.ChallengeId ?? "")?.Track is { } currentTrack && currentTrack != challenge.Track)
        {
            if (directory is not null)
            {
                return (false, $"{workspace.Root} is a workspace for the {currentTrack.Title} track. Pick a new folder for '{challenge.Id}'.");
            }
            var sibling = Path.Combine(Path.GetDirectoryName(workspace.Root)!, challenge.Track.Id);
            if (LearnerWorkspace.At(sibling) is { } existing)
            {
                return Switch(existing, challenge, $"This challenge is in another track, so it uses {sibling}.\n{ChangeDirectoryCommand(sibling)}\n");
            }
            return Create(sibling, challenge, existingWorkspace: false, note: $"This challenge starts a new track, so it gets its own folder. Your {currentTrack.Title} code stays in {workspace.Root}.\n");
        }
        if (workspace is not null && !reset)
        {
            return Switch(workspace, challenge, "");
        }

        var trackFolder = Path.Combine(academyRoot ?? workingDirectory, challenge.Track.Id);
        if (workspace is null && target is null && LearnerWorkspace.At(trackFolder) is { } existingTrack && !reset)
        {
            return Switch(existingTrack, challenge, "");
        }
        var root = workspace?.Root ?? target ?? trackFolder;
        return Create(root, challenge, existingWorkspace: workspace is not null, note: "");
    }

    string ResolveDirectory(string directory)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return directory switch
        {
            "~" => home,
            _ when directory.StartsWith("~/", StringComparison.Ordinal)
                || (OperatingSystem.IsWindows() && directory.StartsWith(@"~\", StringComparison.Ordinal))
                => Path.GetFullPath(directory[2..], home),
            _ => Path.GetFullPath(directory, workingDirectory),
        };
    }

    (bool Ok, string Message) Switch(LearnerWorkspace workspace, Challenge challenge, string note)
    {
        // Copy first, then record the switch, so a failed copy leaves the workspace on the challenge it was on.
        var (added, differing) = Materializer.AddProvidedFiles(challenge, workspace.Root);
        workspace.ChallengeId = challenge.Id;
        workspace.Save();
        RememberWorkspace(workspace.Root);
        var provided = new StringBuilder();
        if (added.Count > 0)
        {
            provided.AppendLine($"Added or updated files this challenge provides: {string.Join(", ", added)}.");
        }
        if (differing.Count > 0)
        {
            provided.AppendLine($"This challenge also provides versions of files you've changed, so they were left alone: {string.Join(", ", differing)}.");
        }
        return (true, $"""
            {note}Switched {workspace.Root} to '{challenge.Id}'. Your own code is kept.
            {provided}To start from this challenge's starter code instead, run: {Commands.Name} start {challenge.Id} --reset

            {Task(challenge)}
            """);
    }

    (bool Ok, string Message) Create(string root, Challenge challenge, bool existingWorkspace, string note)
    {
        root = WorkspacePaths.ForWrite(root);
        if (!existingWorkspace && Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            return (false, $"{root} already exists and isn't an Aspire Academy workspace. Pass --dir to pick another folder.");
        }
        var backup = existingWorkspace ? Materializer.BackUp(root) : null;
        try
        {
            Materializer.Starter(challenge, root);
            new LearnerWorkspace { Root = root, ChallengeId = challenge.Id }.Save();
            RememberWorkspace(root);
        }
        catch (Exception e) when (backup is not null && e is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Couldn't reset {root}. Your previous files are in {backup}.", e);
        }
        // A cloned workspace is already a git repository, so only a standalone folder gets its own.
        var gitNote = !InsideGitRepository(root) ? Materializer.InitializeGit(root) : null;
        var backupNote = backup is null ? "" : $"Previous files moved to {backup}.\n";
        return (true, $"""
            {note}{backupNote}Created {root} with the starter for '{challenge.Id}'.
            {(gitNote is null ? "" : gitNote + "\n")}{ChangeDirectoryCommand(root)}

            {Task(challenge)}
            """);
    }

    static bool InsideGitRepository(string path)
    {
        for (var dir = new DirectoryInfo(path); dir is not null; dir = dir.Parent)
        {
            var marker = Path.Combine(dir.FullName, ".git");
            if (File.Exists(marker) || Directory.Exists(marker))
            {
                return true;
            }
        }
        return false;
    }

    string ChangeDirectoryCommand(string root)
    {
        var path = Path.GetRelativePath(LaunchDirectory, root);
        return OperatingSystem.IsWindows()
            ? $"Set-Location -LiteralPath '{path.Replace("'", "''")}'"
            : $"cd '{(path.StartsWith('-') ? "./" : "")}{path.Replace("'", "'\\''")}'";
    }
    void RememberWorkspace(string root)
    {
        activeWorkspace = root;
        LocalProgress.Update(p => p.LastWorkspace = root);
    }

    public string Task(Challenge challenge)
    {
        var text = new StringBuilder();
        text.AppendLine($"# {challenge.Title}");
        text.AppendLine();
        text.AppendLine(challenge.Task.Trim());
        text.AppendLine();
        text.AppendLine("Checks:");
        foreach (var check in challenge.Checks)
        {
            text.AppendLine($"- {check.Name}");
        }
        var principles = challenge.Principles.Select(id => catalog.Principles.GetValueOrDefault(id)?.Title).OfType<string>().ToList();
        if (principles.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Principles:");
            foreach (var title in principles)
            {
                text.AppendLine($"- {title}");
            }
        }
        if (catalog.FindLesson(challenge) is { } lesson)
        {
            text.AppendLine();
            text.AppendLine($"Lesson: {Catalog.LessonUrl(challenge.Track, lesson)}");
        }
        text.AppendLine();
        text.Append($"When you're ready, run: {Commands.Name} check");
        return text.ToString();
    }

    public string Lesson(Challenge challenge) =>
        catalog.FindLesson(challenge) is { } lesson
            ? $"# {lesson.Title}\n\n{lesson.Body}\n\nOnline: {Catalog.LessonUrl(challenge.Track, lesson)}"
            : "This challenge has no lesson.";

    public string Hint(Challenge challenge, int? number)
    {
        if (challenge.Hints.Count == 0)
        {
            return "This challenge has no hints.";
        }
        var shown = number is { } n
            ? Math.Clamp(n, 1, challenge.Hints.Count)
            : LocalProgress.Update(p => p.RevealNextHint(challenge.Id, challenge.Hints.Count));
        var text = new StringBuilder();
        for (var i = 0; i < shown; i++)
        {
            text.AppendLine($"Hint {i + 1}/{challenge.Hints.Count}: {challenge.Hints[i].Trim()}");
        }
        if (shown < challenge.Hints.Count)
        {
            text.Append($"Run `{Commands.Name} hint` again for the next one.");
        }
        return text.ToString().TrimEnd();
    }

    public string Docs(Challenge challenge)
    {
        var text = new StringBuilder();
        if (catalog.FindLesson(challenge) is { } lesson)
        {
            text.AppendLine($"- Lesson: {lesson.Title}: {Catalog.LessonUrl(challenge.Track, lesson)}");
        }
        foreach (var doc in challenge.Docs)
        {
            text.AppendLine($"- {doc.Title}: {doc.Url}");
        }
        return text.Length == 0 ? "No links for this challenge." : text.ToString().TrimEnd();
    }

    public static string CheckWorkspace(Challenge challenge, string root) =>
        $"Checking '{challenge.Id}' in {Path.GetFullPath(root)}";

    public async Task<GradeReport> CheckAsync(Challenge challenge, string root, Action<string>? progress = null,
        CancellationToken ct = default, bool quick = false)
    {
        progress?.Invoke(CheckWorkspace(challenge, root));
        var report = await ChallengeGrader.GradeAsync(challenge, root, progress, ct, quick);
        if (!quick && report.Passed)
        {
            LocalProgress.Update(p => p.MarkPassed(challenge.Id, report.Results.Where(r => r.Passed).Select(r => r.Id), challenge.CatalogRevision));
        }
        return report;
    }

    // Sends every locally passed challenge the server doesn't have yet. Returns a line for the learner, or null when signed out.
    public async Task<string?> SyncAsync(CancellationToken ct = default) =>
        Credentials.Load() is { } credentials
            ? await SyncAsync(credentials, ct)
            : $"Run `{Commands.Name} login` to sync your progress to learnaspire.dev.";

    async Task<string?> SyncAsync(Credentials credentials, CancellationToken ct)
    {
        var local = LocalProgress.Load();
        if (credentials.AccountKey is not { } account)
        {
            return local.Passes.Count == 0 ? null
                : $"Run `{Commands.Name} login` again to sync. Your progress is saved here.";
        }
        var previousSync = local.SyncedByAccount.GetValueOrDefault(account);
        var pending = local.Passes.Where(pass => previousSync?.Contains(pass.Key) != true).ToList();
        var legacy = local.Passed.Keys.Any(id => !local.Passes.ContainsKey(id));
        if (pending.Count == 0)
        {
            return legacy ? $"Run `{Commands.Name} check` again to sync passes recorded by an older tool." : null;
        }
        var xp = 0;
        var achievements = new List<string>();
        var synced = new List<string>();
        var rejected = new List<string>();
        var failed = new List<string>();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(4));
        foreach (var (id, evidence) in pending)
        {
            if (budget.IsCancellationRequested)
            {
                break;
            }
            try
            {
                var result = await api.SubmitAsync(credentials, id, evidence, budget.Token);
                xp += result.Xp;
                achievements.AddRange(result.NewAchievements ?? []);
                // Only the server's verdict counts. If it changed the checks since this version of the tool, the pass doesn't count yet.
                if (result.Profile?.Challenges?.Contains(id) ?? (result.Xp > 0 || result.AlreadyDone))
                {
                    synced.Add(id);
                }
                else
                {
                    rejected.Add(id);
                }
            }
            catch (Exception e) when (e is HttpRequestException or UnauthorizedAccessException or OperationCanceledException or JsonException)
            {
                failed.Add(id);
            }
        }

        // Another process (the MCP server, say) may have saved progress while we were on the network, so merge into the latest file.
        if (synced.Count > 0)
        {
            LocalProgress.Update(p =>
            {
                if (!p.SyncedByAccount.TryGetValue(account, out var saved))
                {
                    p.SyncedByAccount[account] = saved = [];
                }
                saved.UnionWith(synced);
            });
        }
        ct.ThrowIfCancellationRequested();

        var lines = new List<string>();
        if (synced.Count > 0)
        {
            var text = $"Synced {synced.Count} challenge(s) to {credentials.Login} on learnaspire.dev (+{xp} XP).";
            lines.Add(achievements.Count > 0 ? $"{text} New achievements: {string.Join(", ", achievements)}." : text);
        }
        if (rejected.Count > 0)
        {
            lines.Add($"learnaspire.dev didn't count {string.Join(", $", rejected)} as passed. Its checks may have changed: update with `{Commands.Name} sync` and run `{Commands.Name} check` again.");
        }
        if (failed.Count > 0 || budget.IsCancellationRequested)
        {
            var items = failed.Count > 0 ? $" ({string.Join(", ", failed)})" : "";
            lines.Add($"Couldn't finish syncing to learnaspire.dev{items}. Your progress is saved here; the tool will retry next time.");
        }
        if (legacy)
        {
            lines.Add($"Run `{Commands.Name} check` again to sync passes recorded by an older tool.");
        }
        return lines.Count > 0 ? string.Join(Environment.NewLine, lines) : null;
    }

    public async Task<string> LoginAsync(Credentials credentials, CancellationToken ct = default)
    {
        credentials.Save();
        return $"Signed in as {credentials.Login}." + (await SyncAsync(credentials, ct) is { } note ? $"\n{note}" : "");
    }

    public static string Logout()
    {
        Credentials.Delete();
        return "Signed out. Your local progress is kept.";
    }

    public string FormatReport(Challenge challenge, GradeReport report)
    {
        var text = new StringBuilder();
        var timings = report.Timings;
        var phases = new (string Name, TimeSpan Time)[]
        {
            ("build", timings.Build), ("model", timings.Model), ("start", timings.Start),
            ("runtime checks", timings.Runtime), ("tests and mutants", timings.Tests),
        }.Where(phase => phase.Time >= TimeSpan.FromMilliseconds(10)).Select(phase => $"{phase.Name} {phase.Time.TotalSeconds:F2}s").ToList();
        if (phases.Count > 0)
        {
            text.AppendLine($"Time: {string.Join(", ", phases)}");
        }
        foreach (var warning in report.Warnings)
        {
            text.AppendLine(warning);
        }
        foreach (var r in report.Results)
        {
            text.AppendLine($"{(r.Skipped ? "SKIP" : r.Passed ? "PASS" : "FAIL")}  {r.Name}");
            if (!r.Passed)
            {
                foreach (var line in (r.Message ?? "").Split('\n'))
                {
                    text.AppendLine($"      {line}");
                }
                if (r.Hint is not null)
                {
                    text.AppendLine($"      Hint: {r.Hint.Trim()}");
                }
            }
        }
        text.AppendLine();
        var passed = report.Results.Count(r => r.Passed);
        if (report.Quick)
        {
            text.Append($"{passed}/{report.Results.Count(r => !r.Skipped)} quick checks passed. Quick checks don't record a pass; run `{Commands.Name} check` for the full check.");
        }
        else if (report.Passed)
        {
            text.Append($"All {passed} checks passed. '{challenge.Id}' is done (+{challenge.Xp} XP).");
            if (catalog.Next(challenge) is { } next)
            {
                text.Append($"\nNext up: {Commands.Name} start {next.Id}");
            }
        }
        else
        {
            text.Append($"{passed}/{report.Results.Count} checks passed. Fix the failures above and run `{Commands.Name} check` again.");
        }
        return text.ToString();
    }

    public async Task<string> StatusAsync(CancellationToken ct = default)
    {
        var text = Status();
        if (Credentials.Load() is not { } credentials)
        {
            return $"{text}\nNot signed in. Run `{Commands.Name} login` to sync progress to learnaspire.dev.";
        }
        try
        {
            var me = await api.GetProfileAsync(credentials, ct);
            return me.TryGetProperty("xp", out var xp)
                ? $"{text}\nSigned in as {credentials.Login}: {xp} XP."
                : $"{text}\nSigned in as {credentials.Login}.";
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or UnauthorizedAccessException or TaskCanceledException or JsonException)
        {
            return $"{text}\nSigned in as {credentials.Login}, but learnaspire.dev didn't answer ({e.Message}).";
        }
    }

    public string Status()
    {
        var progress = LocalProgress.Load();
        var all = catalog.Challenges.ToList();
        var done = all.Where(c => progress.Passed.ContainsKey(c.Id)).ToList();
        var text = new StringBuilder();
        text.AppendLine($"Challenges passed: {done.Count}/{all.Count} ({done.Sum(c => c.Xp)} XP on this machine)");
        var selection = FindWorkspace();
        var workspace = selection?.Workspace;
        if (selection is not null)
        {
            text.AppendLine(selection.Description);
            text.AppendLine($"Current challenge: {workspace?.ChallengeId ?? "none"}");
        }
        else
        {
            text.AppendLine($"No workspace found from launch folder: {LaunchDirectory}");
            text.AppendLine("Current challenge: none");
            text.AppendLine($"Start one with `{Commands.Name} start <id>`.");
        }
        var next = NextUnfinished(progress, workspace);
        if (next is not null)
        {
            text.AppendLine($"Next up: {next.Title}");
            text.Append($"Run: {Commands.Name} start {next.Id}");
        }
        return text.ToString().TrimEnd();
    }

    public Challenge? TrackChallenge(LearnerWorkspace? workspace) =>
        workspace?.ChallengeId is { } id ? catalog.FindChallenge(id) : null;

    Challenge? NextUnfinished(LocalProgress progress, LearnerWorkspace? workspace) =>
        TrackChallenge(workspace)?.Track.Challenges.FirstOrDefault(c => !progress.Passed.ContainsKey(c.Id))
        ?? catalog.Challenges.FirstOrDefault(c => !progress.Passed.ContainsKey(c.Id));
}
