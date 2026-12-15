#!/usr/bin/env dotnet
#:project AspireAcademy.Tool
#:property PublishAot=false

// Aspire Academy's grader, CLI and MCP server. Run `dotnet .academy/academy.cs help`.
// It's plain source, so you can read how you're graded. You can edit it too; only your own milestones are at stake.
return await AspireAcademy.Tool.Cli.RunAsync(args, AcademyDirectory());

static string AcademyDirectory([System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
    AppContext.GetData("EntryPointFileDirectoryPath") as string is { Length: > 0 } directory ? directory : Path.GetDirectoryName(source)!;
