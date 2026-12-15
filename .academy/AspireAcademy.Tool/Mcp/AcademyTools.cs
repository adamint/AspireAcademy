using System.ComponentModel;
using AspireAcademy.Tool.Workspace;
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

    [McpServerTool(Name = "start_challenge", Destructive = true), Description("Starts a challenge. Creates a workspace or switches the existing one without replacing learner edits. A challenge in another track gets a sibling workspace. Reset backs up the old files and requires `reset: true` and `confirm: true`.")]
    public string StartChallenge(
        [Description("Challenge id from list_challenges, for example basics-add-apphost.")] string id,
        [Description("Absolute path of the workspace to create or switch. Omit to use the learner's current workspace, or the track's folder in the Aspire Academy workspace.")] string? directory = null,
        [Description("Back up the workspace and replace its files with the challenge's starter code.")] bool reset = false,
        [Description("Set only after the learner explicitly confirms the reset.")] bool confirm = false)
    {
        if (reset && !confirm)
        {
            throw new McpException("Reset requires the learner's confirmation. Pass confirm: true only after they confirm.");
        }
        return academy.Start(id, directory, reset).Message;
    }

    [McpServerTool(Name = "get_task", ReadOnly = true), Description("Reports the workspace path, how it was found, and the current challenge. Also returns the task, checks and lesson. Use this to see where the learner is without editing files or running a check.")]
    public string GetTask()
    {
        var selection = academy.FindWorkspace();
        if (selection is null)
        {
            return $"Launch folder: {academy.LaunchDirectory}\nWorkspace: none\nCurrent challenge: none\n\n{NoChallenge}";
        }
        var challenge = academy.TrackChallenge(selection.Workspace);
        var location = $"{selection.Description}\nCurrent challenge: {selection.Workspace.ChallengeId ?? "none"}";
        return challenge is { } c ? $"{location}\n\n{academy.Task(c)}\n\n---\n\n{academy.Lesson(c)}" : $"{location}\n\n{NoChallenge}";
    }

    [McpServerTool(Name = "get_current_task", ReadOnly = true), Description("Alias for get_task.")]
    public string GetCurrentTask() => GetTask();

    [McpServerTool(Name = "get_hint", ReadOnly = true), Description("Gets hints for the current challenge, revealed one at a time. Prefer nudging the learner over giving the full solution.")]
    public string GetHint([Description("Hint number to show up to (1-based). Omit to reveal the next hint.")] int? number = null) =>
        academy.CurrentChallenge is { } c ? academy.Hint(c, number) : NoChallenge;

    [McpServerTool(Name = "run_check"), Description("Builds and runs code as the current user. Uses the workspace containing the server's launch folder, or an explicit workspace path. Use get_task to see the workspace first.")]
    public async Task<string> RunCheck(IProgress<ProgressNotificationValue> progress, CancellationToken cancellationToken,
        [Description("Run only model checks. A quick check never records a pass.")] bool quick = false,
        [Description("Absolute path of the workspace to grade. Required if the server was not launched inside the selected workspace.")] string? workspace = null)
    {
        LearnerWorkspace? ws;
        if (workspace is not null)
        {
            if (!Path.IsPathFullyQualified(workspace) || LearnerWorkspace.At(workspace) is not { } explicitWorkspace)
            {
                throw new McpException("Pass workspace as the absolute path of an Aspire Academy workspace. Call get_task to see the path.");
            }
            ws = explicitWorkspace;
        }
        else
        {
            var selection = academy.FindWorkspace();
            if (selection is { FromLaunch: false })
            {
                throw new McpException($"{selection.Description}\nThe server wasn't launched inside this workspace. Pass its absolute path as `workspace`, or launch the server inside that folder.");
            }
            ws = selection?.Workspace;
        }
        if (ws is null || academy.TrackChallenge(ws) is not { } c)
        {
            return NoChallenge;
        }
        var step = 0;
        void ReportProgress(string line) => progress.Report(new() { Progress = ++step, Message = line });
        var report = await academy.CheckAsync(c, ws.Root, ReportProgress, cancellationToken, quick);
        var result = $"{Academy.CheckWorkspace(c, ws.Root)}\n\n{academy.FormatReport(c, report)}";
        if (report.Passed)
        {
            ReportProgress(result);
            if (await academy.SyncAsync(cancellationToken) is { } note)
            {
                result += $"\n{note}";
            }
        }
        return result;
    }

    [McpServerTool(Name = "get_progress", ReadOnly = true), Description("Shows the learner's progress: challenges passed, XP, and what's next.")]
    public Task<string> GetProgress(CancellationToken cancellationToken) => academy.StatusAsync(cancellationToken);

    [McpServerTool(Name = "get_docs_links", ReadOnly = true), Description("Gets the lesson and aspire.dev reference links for the current challenge.")]
    public string GetDocsLinks() =>
        academy.CurrentChallenge is { } c ? academy.Docs(c) : NoChallenge;
}
