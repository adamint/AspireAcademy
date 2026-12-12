using System.Net.Mail;

static class OrderEmailPreview
{
    public static void MapOrderEmailPreview(this WebApplication app) =>
        app.MapPost("/dev/preview-order-email", SendAsync);

    private static async Task<IResult> SendAsync(IConfiguration configuration, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(configuration.GetConnectionString("mail"), UriKind.Absolute, out var smtp) ||
            smtp.Scheme != "smtp" || smtp.Port <= 0)
        {
            return Results.Problem("Configure the mail resource in the AppHost first.", statusCode: 503);
        }

        using var client = new SmtpClient(smtp.Host, smtp.Port);
        using var message = new MailMessage(
            "orders@bazaar.test", "buyer@bazaar.test", "Bazaar order preview",
            "Thanks for your order! This message stays in the local preview inbox.");
        await client.SendMailAsync(message, cancellationToken);
        return Results.Accepted();
    }
}
