using System.Text.Json;

namespace AspireAcademy.Tool.Progress;

// Progress on this machine. Passed challenges sync to learnaspire.dev when you're signed in.
public sealed class LocalProgress
{
    public Dictionary<string, DateTimeOffset> Passed { get; set; } = [];
    public Dictionary<string, PassEvidence> Passes { get; set; } = [];
    public Dictionary<string, int> HintsShown { get; set; } = [];
    public Dictionary<string, HashSet<string>> SyncedByAccount { get; set; } = [];
    // The workspace `start` last created or switched. The MCP server falls back to it when its client launched it elsewhere.
    public string? LastWorkspace { get; set; }

    public static string HomeDirectory =>
        Environment.GetEnvironmentVariable("ASPIRE_ACADEMY_HOME") is { Length: > 0 } overridden
            ? overridden
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aspire-academy");

    static string FilePath => Path.Combine(HomeDirectory, "progress.json");

    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static LocalProgress Load()
    {
        try
        {
            return Read();
        }
        catch (JsonException)
        {
            using var gate = AcquireLock(Path.Combine(HomeDirectory, "progress.lock"));
            return ReadOrBackUp();
        }
    }

    static LocalProgress Read()
    {
        try
        {
            var progress = JsonSerializer.Deserialize<LocalProgress>(ReadSnapshot(FilePath), JsonOptions);
            return progress is { Passed: not null, Passes: not null, HintsShown: not null, SyncedByAccount: not null }
                && progress.Passes.Values.All(p => p is { CheckIds: not null, CatalogRevision: not null, ToolVersion: not null })
                && progress.SyncedByAccount.Values.All(p => p is not null)
                ? progress
                : throw new JsonException("Invalid local progress.");
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new();
        }
    }

    static LocalProgress ReadOrBackUp()
    {
        try
        {
            return Read();
        }
        catch (JsonException)
        {
            var backup = Path.Combine(HomeDirectory, $"progress.corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.json");
            File.Move(FilePath, backup);
            Console.Error.WriteLine($"Couldn't read local progress. Moved it to {backup}.");
            return new();
        }
    }

    // The CLI and the MCP server can run at once. Every change goes through here: it holds a lock file while it loads,
    // changes and saves, so one process can't save an older copy over another's update.
    public static T Update<T>(Func<LocalProgress, T> change)
    {
        Directory.CreateDirectory(HomeDirectory);
        using var gate = AcquireLock(Path.Combine(HomeDirectory, "progress.lock"));
        var progress = ReadOrBackUp();
        var result = change(progress);
        progress.Save();
        return result;
    }

    public static void Update(Action<LocalProgress> change) => Update(p => { change(p); return 0; });

    static FileStream AcquireLock(string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(50);
            }
        }
    }

    // A reader must never see a half-written file.
    void Save() => WriteAtomically(FilePath, JsonSerializer.Serialize(this, JsonOptions), ownerOnly: false);

    internal static string ReadSnapshot(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal static void WriteAtomically(string path, string contents, bool ownerOnly)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (ownerOnly && !OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        try
        {
            using (var writer = new StreamWriter(temp, System.Text.Encoding.UTF8, options))
            {
                writer.Write(contents);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public void MarkPassed(string challengeId, IEnumerable<string> checkIds, string catalogRevision)
    {
        var ids = checkIds.Distinct(StringComparer.Ordinal).ToArray();
        if (Passed.TryAdd(challengeId, DateTimeOffset.UtcNow)
            || !Passes.TryGetValue(challengeId, out var previous)
            || previous.CatalogRevision != catalogRevision
            || !previous.CheckIds.SequenceEqual(ids))
        {
            Passes[challengeId] = new(ids, catalogRevision, AcademyApi.ToolVersion);
        }
    }

    public sealed record PassEvidence(string[] CheckIds, string CatalogRevision, string ToolVersion);

    public int RevealNextHint(string challengeId, int hintCount)
    {
        var shown = Math.Min(HintsShown.GetValueOrDefault(challengeId) + 1, hintCount);
        HintsShown[challengeId] = shown;
        return shown;
    }
}
