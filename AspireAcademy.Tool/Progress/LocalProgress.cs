using System.Text.Json;

namespace AspireAcademy.Tool.Progress;

// Progress on this machine. Passed challenges sync to learnaspire.dev when you're signed in.
public sealed class LocalProgress
{
    public Dictionary<string, DateTimeOffset> Passed { get; set; } = [];
    public Dictionary<string, int> HintsShown { get; set; } = [];
    // Challenges the signed-in account already has on the server.
    public HashSet<string> Synced { get; set; } = [];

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
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<LocalProgress>(File.ReadAllText(FilePath), JsonOptions) ?? new()
                : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(HomeDirectory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
    }

    // Returns true the first time a challenge passes.
    public bool MarkPassed(string challengeId)
    {
        if (Passed.ContainsKey(challengeId))
        {
            return false;
        }
        Passed[challengeId] = DateTimeOffset.UtcNow;
        return true;
    }

    public int RevealNextHint(string challengeId, int hintCount)
    {
        var shown = Math.Min(HintsShown.GetValueOrDefault(challengeId) + 1, hintCount);
        HintsShown[challengeId] = shown;
        return shown;
    }
}
