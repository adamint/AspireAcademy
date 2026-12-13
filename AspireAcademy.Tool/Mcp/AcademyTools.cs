using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace AspireAcademy.Tool.Mcp;

// The learner's AI client is the tutor. These tools give it the task, hints and real grader results.
[McpServerToolType]
public sealed class AcademyTools(Academy academy)
{
    const string NoChallenge = "No current challenge. Call list_challenges, then start_challenge with the id the learner picks.";

    [McpServerTool(Name = "list_challenges", ReadOnly = true), Description("Lists Aspire Academy tracks and challenges, with what the learner has passed.")]
    public string ListChallenges() => academy.List();

    [McpServerTool(Name = "start_challenge", Destructive = false), Description("Starts a challenge. With no workspace yet, creates one with the starter code in `directory`. In an existing workspace, switches it to the challenge and only adds missing files; the learner's code is kept.")]
    public string StartChallenge(
        [Description("Challenge id from list_challenges, for example basics-add-apphost.")] string id,
        [Description("Absolute path for a new workspace. Ignored when the learner already has one. Defaults to ./bazaar under the server's working directory.")] string? directory = null)
    {
        var (_, message) = academy.Start(id, academy.Workspace is null ? directory : null, reset: false);
        return message;
    }

    [McpServerTool(Name = "get_current_task", ReadOnly = true), Description("Gets the learner's current challenge: the task, the checks it must pass, and the lesson text. Read this before helping.")]
    public string GetCurrentTask() =>
        academy.CurrentChallenge is { } c ? $"{academy.Task(c)}\n\n---\n\n{academy.Lesson(c)}" : NoChallenge;

    [McpServerTool(Name = "get_hint", ReadOnly = true), Description("Gets hints for the current challenge, revealed one at a time. Prefer nudging the learner over giving the full solution.")]
    public string GetHint([Description("Hint number to show up to (1-based). Omit to reveal the next hint.")] int? number = null) =>
        academy.CurrentChallenge is { } c ? academy.Hint(c, number) : NoChallenge;

    [McpServerTool(Name = "run_check"), Description("Builds the learner's AppHost and grades it against the current challenge's checks. Takes 10-90 seconds. Returns each check as pass or fail with a hint.")]
    public async Task<string> RunCheck(IProgress<ProgressNotificationValue> progress, CancellationToken cancellationToken)
    {
        if (academy.CurrentChallenge is not { } c || academy.Workspace is not { } ws)
        {
            return NoChallenge;
        }
        var step = 0;
        var report = await academy.CheckAsync(c, ws.Root, line => progress.Report(new() { Progress = ++step, Message = line }), cancellationToken);
        return academy.FormatReport(c, report);
    }

    [McpServerTool(Name = "get_progress", ReadOnly = true), Description("Shows the learner's progress: challenges passed, XP, level, streak and what's next.")]
    public Task<string> GetProgress(CancellationToken cancellationToken) => academy.StatusAsync(cancellationToken);

    [McpServerTool(Name = "get_docs_links", ReadOnly = true), Description("Gets the lesson and aspire.dev reference links for the current challenge.")]
    public string GetDocsLinks() =>
        academy.CurrentChallenge is { } c ? academy.Docs(c) : NoChallenge;
}
