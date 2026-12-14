using Microsoft.Extensions.AI;
using Qdrant.Client;

static class CatalogIndex
{
    public static Task WriteAsync(QdrantClient vectors, IEmbeddingGenerator<string, Embedding<float>> model,
        List<Product> products, CancellationToken ct) =>
        throw new NotImplementedException("Write the catalog index before marking ingestion complete.");
}
