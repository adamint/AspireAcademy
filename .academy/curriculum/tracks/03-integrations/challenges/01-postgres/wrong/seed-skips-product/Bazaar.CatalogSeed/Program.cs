using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

var builder = Host.CreateApplicationBuilder(args);
builder.AddNpgsqlDataSource("catalogdb");
using var host = builder.Build();
var dataSource = host.Services.GetRequiredService<NpgsqlDataSource>();
await new ProductStore(dataSource).InitializeAsync();
await using var command = dataSource.CreateCommand("DELETE FROM products WHERE id = 5");
await command.ExecuteNonQueryAsync();

record Product(int Id, string Name, decimal Price);
