using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;

internal static class WorkerControl
{
    internal static async Task StopAsync(DistributedApplication app)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        await app.ResourceNotifications.WaitForResourceAsync("worker", KnownResourceStates.Running, ct);
        await ExecuteAsync(app, KnownResourceCommands.StopCommand, ct);
        await app.ResourceNotifications.WaitForResourceAsync(
            "worker", [KnownResourceStates.Exited, KnownResourceStates.Finished], ct);
    }

    internal static async Task StartAsync(DistributedApplication app)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        await ExecuteAsync(app, KnownResourceCommands.StartCommand, ct);
        await app.ResourceNotifications.WaitForResourceAsync("worker", KnownResourceStates.Running, ct);
    }

    private static async Task ExecuteAsync(DistributedApplication app, string command, CancellationToken ct)
    {
        var commands = app.Services.GetRequiredService<ResourceCommandService>();
        var result = await commands.ExecuteCommandAsync("worker", command, ct);
        if (!result.Success)
        {
            throw new InvalidOperationException($"Could not {command} worker: {result.Message}");
        }
    }
}
