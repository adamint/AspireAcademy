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

    [McpServerTool(Name = "start_challenge", Destructive = true), Description("Starts a challenge. With no workspace, or with `directory` set to a new folder, creates a workspace with the starter code. In the learner's current workspace, switches it to the challenge: it adds the files the challenge provides and replaces files the learner hasn't changed, but never their own code. A challenge in another track gets its own folder next to the current one. `reset: true` replaces the workspace with the starter code.")]
    public string StartChallenge(
        [Description("Challenge id from list_challenges, for example basics-add-apphost.")] string id,
        [Description("Absolute path of the workspace to create or switch. Omit to use the learner's current workspace, or ./bazaar under the server's working directory.")] string? directory = null,
        [Description("Replace the workspace's files with the challenge's starter code. Only when the learner asks for it.")] bool reset = false) =>
        academy.Start(id, directory, reset).Message;

    [McpServerTool(Name = "get_current_task", ReadOnly = true), Description("Gets the learner's current challenge: the task, the checks it must pass, and the lesson text. Read this before helping.")]
    public string GetCurrentTask() =>
        academy.CurrentChallenge is { } c ? $"{academy.Task(c)}\n\n---\n\n{academy.Lesson(c)}" : NoChallenge;

    [McpServerTool(Name = "get_hint", ReadOnly = true), Description("Gets hints for the current challenge, revealed one at a time. Prefer nudging the learner over giving the full solution.")]
    public string GetHint([Description("Hint number to show up to (1-based). Omit to reveal the next hint.")] int? number = null) =>
        academy.CurrentChallenge is { } c ? academy.Hint(c, number) : NoChallenge;

    [McpServerTool(Name = "run_check"), Description("Builds the learner's AppHost and grades it against the current challenge's checks. Takes 10-90 seconds. Returns each check as pass or fail with a hint.")]
    public async Task<string> RunCheck(IProgress<ProgressNotificationValue> progress, CancellationToken cancellationToken)
    {
        // Resolve the workspace once, so the challenge and the folder can't come from two different places.
        if (academy.Workspace is not { } ws || (ws.ChallengeId is { } id ? academy.Catalog.FindChallenge(id) : null) is not { } c)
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
