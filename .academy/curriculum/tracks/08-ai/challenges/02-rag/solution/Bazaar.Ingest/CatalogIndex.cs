using Microsoft.Extensions.AI;
using Qdrant.Client;
using Qdrant.Client.Grpc;

static class CatalogIndex
{
    public static async Task WriteAsync(QdrantClient vectors, IEmbeddingGenerator<string, Embedding<float>> model,
        List<Product> products, CancellationToken ct)
    {
        var embeddings = await model.GenerateAsync(products.Select(p => p.Name), cancellationToken: ct);
        if (!await vectors.CollectionExistsAsync("catalog", cancellationToken: ct))
            await vectors.CreateCollectionAsync("catalog", new VectorParams
            {
                Size = (ulong)embeddings[0].Vector.Length,
                Distance = Distance.Cosine
            }, cancellationToken: ct);

        var points = products.Select((p, index) => new PointStruct
        {
            Id = (ulong)p.Id,
            Vectors = embeddings[index].Vector.ToArray(),
            Payload = { ["name"] = p.Name }
        }).ToArray();
        await vectors.UpsertAsync("catalog", points, wait: true, cancellationToken: ct);
    }
}
