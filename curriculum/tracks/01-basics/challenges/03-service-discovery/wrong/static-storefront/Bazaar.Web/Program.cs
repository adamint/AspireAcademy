var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

var app = builder.Build();

app.MapDefaultEndpoints();

app.MapGet("/", () => Results.Content("""
    <!doctype html><title>Bazaar</title><h1>Bazaar</h1><ul>
    <li>Walnut desk organizer: $34.00</li>
    <li>Ceramic pour-over set: $48.50</li>
    <li>Wool throw blanket: $89.00</li>
    <li>Brass desk lamp: $120.00</li>
    </ul>
    """, "text/html"));

app.Run();
