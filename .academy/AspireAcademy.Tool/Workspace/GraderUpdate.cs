using System.IO.Compression;

namespace AspireAcademy.Tool.Workspace;

// Keeps a learner workspace's .academy/ folder (grader, curriculum, MCP server) current.
// It only ever writes inside .academy/, so the learner's track folders are never touched.
public static class GraderUpdate
{
    const string VersionFile = "version";
    const string DefaultVersionUrl = "https://raw.githubusercontent.com/adamint/AspireAcademy/workspace/.academy/version";
    const string DefaultZipUrl = "https://codeload.github.com/adamint/AspireAcademy/zip/refs/heads/workspace";
    static readonly HashSet<string> BuildOutput = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj" };

    public static string? LocalVersion(string academyDirectory)
    {
        var path = Path.Combine(academyDirectory, VersionFile);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }

    // Returns a line for the learner, or null when there's nothing worth saying.
    public static async Task<string?> UpdateAsync(string academyDirectory, bool explicitRequest, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        var source = Environment.GetEnvironmentVariable("ASPIRE_ACADEMY_WORKSPACE_SOURCE");
        if (string.Equals(source, "off", StringComparison.OrdinalIgnoreCase))
        {
            return explicitRequest ? "Updates are off (ASPIRE_ACADEMY_WORKSPACE_SOURCE=off)." : null;
        }
        var local = LocalVersion(academyDirectory);
        if (local is null && !explicitRequest)
        {
            // A developer checkout, not a published workspace.
            return null;
        }
        var (versionUrl, zipUrl) = source is { Length: > 0 }
            ? ($"{source.TrimEnd('/')}/version", $"{source.TrimEnd('/')}/workspace.zip")
            : (DefaultVersionUrl, DefaultZipUrl);

        using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"aspire-academy/{local ?? "dev"}");
        try
        {
            string remote;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                remote = (await http.GetStringAsync(versionUrl, timeout.Token)).Trim();
            }
            if (remote == local)
            {
                return explicitRequest ? $"The grader is up to date ({Short(local)})." : null;
            }
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                await using var zip = await http.GetStreamAsync(zipUrl, timeout.Token);
                using var buffer = new MemoryStream();
                await zip.CopyToAsync(buffer, timeout.Token);
                buffer.Position = 0;
                Apply(buffer, academyDirectory);
            }
            return $"Updated the grader to {Short(LocalVersion(academyDirectory))}. Your code wasn't touched.";
        }
        catch (Exception e) when (!ct.IsCancellationRequested
            && e is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            var reason = e is OperationCanceledException ? "timed out" : e.Message.ReplaceLineEndings(" ");
            return $"Couldn't update the grader ({reason}). Continuing with the current version.";
        }
    }

    // Replaces .academy/ with the zip's copy. Accepts a GitHub branch zip (one top-level folder) or a zip with .academy/ at its root.
    // bin/ and obj/ survive so the next run doesn't rebuild from scratch. The version file is written last, so an interrupted update retries.
    public static void Apply(Stream zipStream, string academyDirectory)
    {
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
        var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            // Either ".academy/..." or "<one top-level folder>/.academy/...".
            var firstSlash = name.IndexOf('/');
            var start = name.StartsWith(".academy/", StringComparison.Ordinal) ? 0
                : firstSlash > 0 && name.AsSpan(firstSlash + 1).StartsWith(".academy/", StringComparison.Ordinal) ? firstSlash + 1
                : -1;
            if (start < 0 || name.EndsWith('/'))
            {
                continue;
            }
            files[name[(start + ".academy/".Length)..]] = entry;
        }
        if (!files.ContainsKey("academy.cs") || !files.ContainsKey(VersionFile))
        {
            throw new InvalidDataException("The download isn't an Aspire Academy workspace.");
        }

        var root = WorkspacePaths.FullPath(academyDirectory);
        Directory.CreateDirectory(root);
        foreach (var (relative, entry) in files.Where(f => f.Key != VersionFile))
        {
            var target = WorkspacePaths.ForWrite(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }

        var wanted = new HashSet<string>(files.Keys.Select(k => k.Replace('/', Path.DirectorySeparatorChar)),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file);
            if (!wanted.Contains(relative) && !relative.Split(Path.DirectorySeparatorChar).Any(BuildOutput.Contains))
            {
                File.Delete(file);
            }
        }
        foreach (var dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            if (!Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
            }
        }

        files[VersionFile].ExtractToFile(WorkspacePaths.ForWrite(root, VersionFile), overwrite: true);
    }

    static string Short(string? version) => version is { Length: > 12 } ? version[..12] : version ?? "unknown";
}
