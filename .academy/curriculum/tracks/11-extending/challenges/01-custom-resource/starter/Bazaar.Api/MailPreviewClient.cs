using System.Diagnostics;
using System.Net.Mail;
using System.Net.Sockets;
using Microsoft.Extensions.Diagnostics.HealthChecks;

sealed class MailPreviewClient(string? connectionString) : IHealthCheck
{
    public const string ActivitySourceName = "Bazaar.MailPreview";
    public const string HealthCheckName = "mail-preview";
    private static readonly ActivitySource Source = new(ActivitySourceName);

    public async Task<bool> SendAsync(CancellationToken ct)
    {
        using var activity = Source.StartActivity("mail.preview.send", ActivityKind.Client);
        activity?.SetTag("network.protocol.name", "smtp");
        if (GetLocalEndpoint() is not { } smtp)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            return false;
        }

        using var client = new SmtpClient(smtp.IdnHost, smtp.Port);
        using var message = new MailMessage("orders@bazaar.test", "buyer@bazaar.test",
            "Bazaar order preview", "This message stays in the local preview inbox.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            await client.SendMailAsync(message, timeout.Token);
            return true;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is SmtpException or OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            return false;
        }
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        if (GetLocalEndpoint() is not { } smtp)
        {
            return HealthCheckResult.Unhealthy("A local SMTP address is not configured.");
        }

        using var socket = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await socket.ConnectAsync(smtp.IdnHost, smtp.Port, timeout.Token);
            using var reader = new StreamReader(socket.GetStream());
            // A proxy can accept a socket even when the SMTP listener behind it is unavailable.
            var greeting = await reader.ReadLineAsync(timeout.Token);
            if (greeting is not null && (greeting.StartsWith("220 ") || greeting.StartsWith("220-")))
            {
                return HealthCheckResult.Healthy();
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is SocketException or IOException or OperationCanceledException)
        {
        }

        return HealthCheckResult.Unhealthy("The local SMTP listener did not greet the client.");
    }

    private Uri? GetLocalEndpoint() =>
        Uri.TryCreate(connectionString, UriKind.Absolute, out var smtp) &&
        smtp.Scheme == "smtp" && smtp.IsLoopback && smtp.Port > 0 ? smtp : null;
}
