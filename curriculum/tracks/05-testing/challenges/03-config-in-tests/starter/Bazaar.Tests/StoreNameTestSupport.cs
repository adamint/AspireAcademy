using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;

internal static class StoreNameTestSupport
{
    internal static async Task UpdateAsync(DistributedApplication app, string value)
    {
        var model = app.Services.GetRequiredService<DistributedApplicationModel>();
        var parameter = model.Resources.OfType<ParameterResource>().Single(resource => resource.Name == "store-name");
        var commands = app.Services.GetRequiredService<ResourceCommandService>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;

        await parameter.SetValueAsync(value, ct);
        await RunCommandAsync(KnownResourceCommands.StopCommand);
        await app.ResourceNotifications.WaitForResourceAsync(
            "web", [KnownResourceStates.Exited, KnownResourceStates.Finished], ct);
        await RunCommandAsync(KnownResourceCommands.StartCommand);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("web", ct);

        async Task RunCommandAsync(string command)
        {
            var result = await commands.ExecuteCommandAsync("web", command, ct);
            if (!result.Success)
            {
                throw new InvalidOperationException($"Could not {command} web: {result.Message}");
            }
        }
    }
}
