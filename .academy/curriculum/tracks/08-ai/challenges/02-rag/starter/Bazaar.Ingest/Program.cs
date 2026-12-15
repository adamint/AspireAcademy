using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Qdrant.Client;

var builder = Host.CreateApplicationBuilder(args);
builder.AddServiceDefaults();
builder.AddNpgsqlDataSource("catalogdb");
builder.AddOpenAIClient("embeddings").AddEmbeddingGenerator();
builder.AddQdrantClient("vectors");
using var host = builder.Build();
await host.StartAsync();
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var ct = deadline.Token;
var dataSource = host.Services.GetRequiredService<Npgsql.NpgsqlDataSource>();
await AcademyFixtures.SeedUntrustedRecordAsync(dataSource, ct);
var store = new ProductStore(dataSource);
var products = await store.ListAsync(ct);
await CatalogIndex.WriteAsync(
    host.Services.GetRequiredService<QdrantClient>(),
    host.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(), products, ct);
await host.StopAsync();

record Product(int Id, string Name, decimal Price);
