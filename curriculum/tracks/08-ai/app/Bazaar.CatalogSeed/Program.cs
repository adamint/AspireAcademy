using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

var builder = Host.CreateApplicationBuilder(args);
builder.AddNpgsqlDataSource("catalogdb");
using var host = builder.Build();
await new ProductStore(host.Services.GetRequiredService<NpgsqlDataSource>()).InitializeAsync();

record Product(int Id, string Name, decimal Price);
