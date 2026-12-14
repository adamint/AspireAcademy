using System.Net;
using System.Text.Json;
using Microsoft.Azure.Cosmos;

namespace AspireAcademy.Api.Data;

public interface IAcademyStore
{
    Task<bool> IsReadyAsync(CancellationToken ct);

    Task<UserDoc?> GetUserAsync(string id, CancellationToken ct = default);

    // Returning null leaves an existing user unchanged. Retries on concurrent writes.
    Task<UserDoc> UpdateUserAsync(string id, Func<UserDoc?, UserDoc?> change, CancellationToken ct = default, UserDoc? snapshot = null);

    Task<bool> DeleteUserAsync(UserDoc snapshot, CancellationToken ct = default);
}

public sealed class CosmosAcademyStore(CosmosClient client, IConfiguration configuration) : IAcademyStore
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Skip,
    };

    readonly Container container = client.GetContainer(
        configuration["Cosmos:Database"] ?? "academy",
        configuration["Cosmos:Container"] ?? "academy");

    public async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        try
        {
            await container.ReadContainerAsync(cancellationToken: ct);
            return true;
        }
        catch (CosmosException)
        {
            return false;
        }
    }

    public async Task<UserDoc?> GetUserAsync(string id, CancellationToken ct = default)
    {
        try
        {
            var response = await container.ReadItemAsync<UserDoc>(id, new PartitionKey(UserDoc.Partition), cancellationToken: ct);
            response.Resource.ETag = response.ETag;
            return response.Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<UserDoc> UpdateUserAsync(string id, Func<UserDoc?, UserDoc?> change, CancellationToken ct = default, UserDoc? snapshot = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            var existing = attempt == 0 && snapshot is not null ? snapshot : await GetUserAsync(id, ct);
            var updated = change(existing);
            if (updated is null)
            {
                return existing ?? throw new InvalidOperationException("No user to leave unchanged.");
            }
            try
            {
                var response = existing is null
                    ? await container.CreateItemAsync(updated, new PartitionKey(UserDoc.Partition), cancellationToken: ct)
                    : await container.ReplaceItemAsync(updated, id, new PartitionKey(UserDoc.Partition),
                        new ItemRequestOptions { IfMatchEtag = existing.ETag }, ct);
                response.Resource.ETag = response.ETag;
                return response.Resource;
            }
            catch (CosmosException ex) when (attempt < 4 && ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict or HttpStatusCode.NotFound)
            {
                // Someone else wrote (or deleted the account) first. Read again and reapply.
            }
        }
    }

    public async Task<bool> DeleteUserAsync(UserDoc snapshot, CancellationToken ct = default)
    {
        var existing = snapshot;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await container.DeleteItemAsync<UserDoc>(existing.Id, new PartitionKey(UserDoc.Partition),
                    new ItemRequestOptions { IfMatchEtag = existing.ETag }, ct);
                return true;
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                return false;
            }
            catch (CosmosException ex) when (attempt < 4 && ex.StatusCode == HttpStatusCode.PreconditionFailed)
            {
                var latest = await GetUserAsync(snapshot.Id, ct);
                if (latest is null || latest.AccountGeneration != snapshot.AccountGeneration)
                {
                    return false;
                }
                existing = latest;
            }
        }
    }
}
