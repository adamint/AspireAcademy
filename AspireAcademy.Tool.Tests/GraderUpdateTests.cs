extern alias tool;
using System.IO.Compression;
using System.Net;
using System.Text;
using tool::AspireAcademy.Tool.Workspace;

namespace AspireAcademy.Tool.Tests;

public sealed class GraderUpdateTests
{
    static MemoryStream Zip(params (string Name, string Text)[] files)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in files)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(text);
            }
        }
        stream.Position = 0;
        return stream;
    }

    static (string Root, string Academy) Workspace()
    {
        var root = Repo.TempDir();
        var academy = Path.Combine(root, ".academy");
        Directory.CreateDirectory(Path.Combine(academy, "curriculum"));
        Directory.CreateDirectory(Path.Combine(academy, "AspireAcademy.Tool", "bin"));
        Directory.CreateDirectory(Path.Combine(root, "basics"));
        File.WriteAllText(Path.Combine(academy, "academy.cs"), "old");
        File.WriteAllText(Path.Combine(academy, "version"), "v1");
        File.WriteAllText(Path.Combine(academy, "curriculum", "stale.yaml"), "gone");
        File.WriteAllText(Path.Combine(academy, "AspireAcademy.Tool", "bin", "cache.dll"), "kept");
        File.WriteAllText(Path.Combine(root, "basics", "Program.cs"), "learner code");
        return (root, academy);
    }

    [Fact]
    public void ApplyReplacesTheGraderAndLeavesLearnerCodeAndBuildOutput()
    {
        var (root, academy) = Workspace();

        GraderUpdate.Apply(Zip(
            ("AspireAcademy-workspace/.academy/academy.cs", "new"),
            ("AspireAcademy-workspace/.academy/version", "v2"),
            ("AspireAcademy-workspace/.academy/curriculum/tracks.yaml", "tracks"),
            ("AspireAcademy-workspace/basics/Program.cs", "starter that must not overwrite learner code")), academy);

        Assert.Equal("new", File.ReadAllText(Path.Combine(academy, "academy.cs")));
        Assert.Equal("v2", GraderUpdate.LocalVersion(academy));
        Assert.True(File.Exists(Path.Combine(academy, "curriculum", "tracks.yaml")));
        Assert.False(File.Exists(Path.Combine(academy, "curriculum", "stale.yaml")));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(academy, "AspireAcademy.Tool", "bin", "cache.dll")));
        Assert.Equal("learner code", File.ReadAllText(Path.Combine(root, "basics", "Program.cs")));
    }

    [Fact]
    public void ApplyRejectsAZipThatIsNotAWorkspaceAndChangesNothing()
    {
        var (_, academy) = Workspace();

        Assert.Throws<InvalidDataException>(() => GraderUpdate.Apply(Zip(("x/.academy/curriculum/a.yaml", "a")), academy));
        Assert.Throws<IOException>(() => GraderUpdate.Apply(Zip(
            (".academy/academy.cs", "new"), (".academy/version", "v2"), (".academy/../../escape.txt", "x")), academy));

        Assert.Equal("v1", GraderUpdate.LocalVersion(academy));
        Assert.True(File.Exists(Path.Combine(academy, "curriculum", "stale.yaml")));
    }

    [Fact]
    public async Task UpdateDownloadsOnlyWhenTheVersionChanges()
    {
        var (_, academy) = Workspace();
        var source = new FakeSource("v1");
        Environment.SetEnvironmentVariable("ASPIRE_ACADEMY_WORKSPACE_SOURCE", "https://example.test/ws");
        try
        {
            Assert.Null(await GraderUpdate.UpdateAsync(academy, explicitRequest: false, default, source));
            Assert.Equal(0, source.ZipRequests);

            source.Version = "v2";
            var note = await GraderUpdate.UpdateAsync(academy, explicitRequest: false, default, source);
            Assert.Contains("Updated the grader to v2", note);
            Assert.Equal(1, source.ZipRequests);
            Assert.Equal("v2", GraderUpdate.LocalVersion(academy));

            source.Fail = true;
            source.Version = "v3";
            Assert.StartsWith("Couldn't update the grader", await GraderUpdate.UpdateAsync(academy, explicitRequest: false, default, source));
            Assert.Equal("v2", GraderUpdate.LocalVersion(academy));
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPIRE_ACADEMY_WORKSPACE_SOURCE", null);
        }
    }

    sealed class FakeSource(string version) : HttpMessageHandler
    {
        public string Version { get; set; } = version;
        public bool Fail { get; set; }
        public int ZipRequests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/version"))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Version + "\n") });
            }
            ZipRequests++;
            if (Fail)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
            }
            var zip = Zip((".academy/academy.cs", "new"), (".academy/version", Version));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(zip) });
        }
    }
}
