using System.Text.Json;
using System.Text;
using AspireAcademy.Tool.Curriculum;
using AspireAcademy.Tool.Grading;
using AspireAcademy.Tool.Progress;
using AspireAcademy.Tool.Workspace;

namespace AspireAcademy.Tool;

// Everything the CLI and the MCP server can do. Methods return plain text so both can share it.
// rememberLastWorkspace is for the MCP server: AI clients often launch it outside the learner's workspace.
public sealed class Academy(Catalog catalog, string workingDirectory, AcademyApi? api = null, bool rememberLastWorkspace = false)
{
    readonly AcademyApi api = api ?? AcademyApi.Create();

    public AcademyApi Api => this.api;

    public Catalog Catalog => catalog;

    public LearnerWorkspace? Workspace =>
        LearnerWorkspace.Find(workingDirectory)
        ?? (rememberLastWorkspace && LocalProgress.Load().LastWorkspace is { } last ? LearnerWorkspace.At(last) : null);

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
        text.Append("Start one with: aspire-academy start <id>");
        return text.ToString();
    }

    public (bool Ok, string Message) Start(string id, string? directory, bool reset)
    {
        var challenge = catalog.FindChallenge(id);
        if (challenge is null)
        {
            return (false, $"Unknown challenge '{id}'. Run `aspire-academy list` to see them.");
        }

        var workspace = directory is null ? Workspace : LearnerWorkspace.At(Path.GetFullPath(directory, workingDirectory));
        if (workspace is not null && !reset
            && catalog.FindChallenge(workspace.ChallengeId ?? "")?.Track is { } currentTrack && currentTrack != challenge.Track)
        {
            // Each track starts from its own reference app (tracks 3-8 all branch off where track 2 ends), so a new
            // track gets its own folder next to this one. Your code from the last track stays where it is.
            if (directory is not null)
            {
                return (false, $"{workspace.Root} is a workspace for the {currentTrack.Title} track. Pick a new folder for '{challenge.Id}'.");
            }
            var sibling = Path.Combine(Path.GetDirectoryName(workspace.Root)!, $"{LearnerWorkspace.DefaultFolder}-{challenge.Track.Id}");
            if (LearnerWorkspace.At(sibling) is { } existing)
            {
                return Switch(existing, challenge, $"This challenge is in another track, so it uses {sibling}.\ncd {Path.GetRelativePath(workingDirectory, sibling)}\n");
            }
            return Create(sibling, challenge, existingWorkspace: false, note: $"This challenge starts a new track, so it gets its own folder. Your {currentTrack.Title} code stays in {workspace.Root}.\n");
        }
        if (workspace is not null && !reset)
        {
            return Switch(workspace, challenge, "");
        }

        var root = workspace?.Root ?? Path.GetFullPath(directory ?? LearnerWorkspace.DefaultFolder, workingDirectory);
        if (workspace is null && Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            return (false, $"{root} already exists and isn't an Aspire Academy workspace. Pass --dir to pick another folder.");
        }
        return Create(root, challenge, existingWorkspace: workspace is not null, note: "");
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
            {provided}To start from this challenge's starter code instead, run: aspire-academy start {challenge.Id} --reset

            {Task(challenge)}
            """);
    }

    (bool Ok, string Message) Create(string root, Challenge challenge, bool existingWorkspace, string note)
    {
        if (!existingWorkspace && Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            return (false, $"{root} already exists and isn't an Aspire Academy workspace. Pass --dir to pick another folder.");
        }
        if (existingWorkspace)
        {
            Materializer.Clear(root);
        }
        Materializer.Starter(challenge, root);
        new LearnerWorkspace { Root = root, ChallengeId = challenge.Id }.Save();
        RememberWorkspace(root);
        return (true, $"""
            {note}Created {root} with the starter for '{challenge.Id}'.
            cd {Path.GetRelativePath(workingDirectory, root)}

            {Task(challenge)}
            """);
    }
    static void RememberWorkspace(string root)
    {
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
        if (catalog.FindLesson(challenge) is { } lesson)
        {
            text.AppendLine();
            text.AppendLine($"Lesson: {Catalog.LessonUrl(challenge.Track, lesson)}");
        }
        text.AppendLine();
        text.Append("When you're ready, run: aspire-academy check");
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
            text.Append("Run `aspire-academy hint` again for the next one.");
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

    public async Task<GradeReport> CheckAsync(Challenge challenge, string root, Action<string>? progress = null, CancellationToken ct = default)
    {
        var report = await ChallengeGrader.GradeAsync(challenge, root, progress, ct);
        if (report.Passed)
        {
            LocalProgress.Update(p => p.MarkPassed(challenge.Id));
            report.SyncNote = await SyncAsync(ct);
        }
        return report;
    }

    // Sends every locally passed challenge the server doesn't have yet. Returns a line for the learner, or null when signed out.
    public async Task<string?> SyncAsync(CancellationToken ct = default)
    {
        if (Credentials.Load() is not { } credentials)
        {
            return "Sign in with `aspire-academy login` to earn XP and show up on the leaderboard.";
        }
        var local = LocalProgress.Load();
        var pending = local.Passed.Keys.Where(id => !local.Synced.Contains(id)).Select(catalog.FindChallenge).OfType<Challenge>().ToList();
        if (pending.Count == 0)
        {
            return null;
        }
        var xp = 0;
        var achievements = new List<string>();
        var synced = new List<string>();
        var rejected = new List<string>();
        string? error = null;
        try
        {
            foreach (var challenge in pending)
            {
                var result = await api.SubmitAsync(credentials, challenge.Id, AcademyApi.AllPassed(challenge), ct);
                xp += result.Xp;
                achievements.AddRange(result.NewAchievements);
                // Only the server's verdict counts. If it changed the checks since this version of the tool, the pass doesn't count yet.
                if (result.Profile?.Challenges.Contains(challenge.Id) ?? (result.Xp > 0 || result.AlreadyDone))
                {
                    synced.Add(challenge.Id);
                }
                else
                {
                    rejected.Add(challenge.Id);
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or UnauthorizedAccessException or TaskCanceledException or JsonException)
        {
            error = e.Message;
        }

        // Another process (the MCP server, say) may have saved progress while we were on the network, so merge into the latest file.
        if (synced.Count > 0)
        {
            LocalProgress.Update(p => p.Synced.UnionWith(synced));
        }

        var lines = new List<string>();
        if (synced.Count > 0)
        {
            var text = $"Synced {synced.Count} challenge(s) to {credentials.Login} on learnaspire.dev (+{xp} XP).";
            lines.Add(achievements.Count > 0 ? $"{text} New achievements: {string.Join(", ", achievements)}." : text);
        }
        if (rejected.Count > 0)
        {
            lines.Add($"learnaspire.dev didn't count {string.Join(", ", rejected)} as passed. Its checks may have changed: update with `dotnet tool update -g AspireAcademy.Tool` and run `aspire-academy check` again.");
        }
        if (error is not null)
        {
            lines.Add($"Couldn't sync to learnaspire.dev ({error}). Your progress is saved here and will sync next time.");
        }
        return lines.Count > 0 ? string.Join(Environment.NewLine, lines) : null;
    }

    public async Task<string> LoginAsync(Credentials credentials, CancellationToken ct = default)
    {
        credentials.Save();
        LocalProgress.Update(p => p.Synced.Clear());
        return $"Signed in as {credentials.Login}." + (await SyncAsync(ct) is { } note ? $"\n{note}" : "");
    }

    public static string Logout()
    {
        Credentials.Delete();
        LocalProgress.Update(p => p.Synced.Clear());
        return "Signed out. Your local progress is kept.";
    }

    public string FormatReport(Challenge challenge, GradeReport report)
    {
        var text = new StringBuilder();
        foreach (var r in report.Results)
        {
            text.AppendLine($"{(r.Passed ? "PASS" : "FAIL")}  {r.Name}");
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
        if (report.Passed)
        {
            text.Append($"All {passed} checks passed. '{challenge.Id}' is done (+{challenge.Xp} XP).");
            if (catalog.Next(challenge) is { } next)
            {
                text.Append($"\nNext up: aspire-academy start {next.Id}");
            }
        }
        else
        {
            text.Append($"{passed}/{report.Results.Count} checks passed. Fix the failures above and run `aspire-academy check` again.");
        }
        if (report.SyncNote is { } note)
        {
            text.Append($"\n{note}");
        }
        return text.ToString();
    }

    public async Task<string> StatusAsync(CancellationToken ct = default)
    {
        var text = Status();
        if (Credentials.Load() is not { } credentials)
        {
            return $"{text}\nNot signed in. Run `aspire-academy login` to sync progress to learnaspire.dev.";
        }
        try
        {
            var me = await api.GetProfileAsync(credentials, ct);
            return $"{text}\nSigned in as {credentials.Login}: level {me.GetProperty("level")}, {me.GetProperty("xp")} XP, {me.GetProperty("streak")}-day streak.";
        }
        catch (Exception e) when (e is HttpRequestException or UnauthorizedAccessException or TaskCanceledException)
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
        if (Workspace is { } ws)
        {
            text.AppendLine($"Workspace: {ws.Root}");
            text.AppendLine($"Current challenge: {CurrentChallenge?.Id ?? "none"}");
        }
        else
        {
            text.AppendLine("Not in a workspace. Start one with `aspire-academy start <id>`.");
        }
        var next = all.FirstOrDefault(c => !progress.Passed.ContainsKey(c.Id));
        if (next is not null)
        {
            text.Append($"Next unfinished challenge: {next.Id} ({next.Title})");
        }
        return text.ToString().TrimEnd();
    }
}
