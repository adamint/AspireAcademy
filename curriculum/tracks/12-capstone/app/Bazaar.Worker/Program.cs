var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddRabbitMQClient("messaging", settings => settings.DisableTracing = true);
builder.AddNpgsqlDataSource("catalogdb");
builder.Services.AddHostedService<OrderWorker>();

await builder.Build().RunAsync();
