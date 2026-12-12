using System.ComponentModel;
using ModelContextProtocol.Server;

namespace AspireAcademy.Tool.Mcp;

// The learner's AI client is the tutor. These tools give it the task, hints and real grader results.
[McpServerToolType]
public sealed class AcademyTools(Academy academy)
{
    const string NoChallenge = "No current challenge. Ask the learner to run `aspire-academy start <id>` in their workspace, or call list_challenges.";

    [McpServerTool(Name = "list_challenges", ReadOnly = true), Description("Lists Aspire Academy tracks and challenges, with what the learner has passed.")]
    public string ListChallenges() => academy.List();

    [McpServerTool(Name = "get_current_task", ReadOnly = true), Description("Gets the learner's current challenge: the task, the checks it must pass, and the lesson text. Read this before helping.")]
    public string GetCurrentTask() =>
        academy.CurrentChallenge is { } c ? $"{academy.Task(c)}\n\n---\n\n{academy.Lesson(c)}" : NoChallenge;

    [McpServerTool(Name = "get_hint", ReadOnly = true), Description("Gets hints for the current challenge, revealed one at a time. Prefer nudging the learner over giving the full solution.")]
    public string GetHint([Description("Hint number to show up to (1-based). Omit to reveal the next hint.")] int? number = null) =>
        academy.CurrentChallenge is { } c ? academy.Hint(c, number) : NoChallenge;

    [McpServerTool(Name = "run_check"), Description("Builds the learner's AppHost and grades it against the current challenge's checks. Takes 10-90 seconds. Returns each check as pass or fail with a hint.")]
    public async Task<string> RunCheck(CancellationToken cancellationToken)
    {
        if (academy.CurrentChallenge is not { } c || academy.Workspace is not { } ws)
        {
            return NoChallenge;
        }
        var report = await academy.CheckAsync(c, ws.Root, ct: cancellationToken);
        return academy.FormatReport(c, report);
    }

    [McpServerTool(Name = "get_progress", ReadOnly = true), Description("Shows the learner's progress: challenges passed, XP, level, streak and what's next.")]
    public Task<string> GetProgress(CancellationToken cancellationToken) => academy.StatusAsync(cancellationToken);

    [McpServerTool(Name = "get_docs_links", ReadOnly = true), Description("Gets the lesson and aspire.dev reference links for the current challenge.")]
    public string GetDocsLinks() =>
        academy.CurrentChallenge is { } c ? academy.Docs(c) : NoChallenge;
}
