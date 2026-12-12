using System.Net;
using System.Text.Json;
using Microsoft.Azure.Cosmos;

namespace AspireAcademy.Api.Data;

public interface IAcademyStore
{
    Task<UserDoc?> GetUserAsync(string id, CancellationToken ct = default);

    // Creates the user if it doesn't exist, then applies the change. Retries on concurrent writes.
    Task<UserDoc> UpdateUserAsync(string id, Func<UserDoc?, UserDoc> change, CancellationToken ct = default);

    Task DeleteUserAsync(string id, CancellationToken ct = default);

    Task<List<UserDoc>> TopUsersAsync(bool weekly, DateOnly weekStart, int take, CancellationToken ct = default);

    Task<LeaderboardDoc?> GetLeaderboardAsync(string id, CancellationToken ct = default);

    Task SaveLeaderboardAsync(LeaderboardDoc leaderboard, CancellationToken ct = default);
}

public sealed class CosmosAcademyStore(CosmosClient client, IConfiguration configuration) : IAcademyStore
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    readonly Container container = client.GetContainer(
        configuration["Cosmos:Database"] ?? "academy",
        configuration["Cosmos:Container"] ?? "academy");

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

    public async Task<UserDoc> UpdateUserAsync(string id, Func<UserDoc?, UserDoc> change, CancellationToken ct = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            var existing = await GetUserAsync(id, ct);
            var updated = change(existing);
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

    public async Task DeleteUserAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await container.DeleteItemAsync<UserDoc>(id, new PartitionKey(UserDoc.Partition), cancellationToken: ct);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
        }
    }

    public async Task<List<UserDoc>> TopUsersAsync(bool weekly, DateOnly weekStart, int take, CancellationToken ct = default)
    {
        var query = weekly
            ? new QueryDefinition("SELECT TOP @take * FROM c WHERE c.pk = @pk AND c.hideFromLeaderboard = false AND c.weekStart = @week AND c.weeklyXp > 0 ORDER BY c.weeklyXp DESC")
                .WithParameter("@week", weekStart.ToString("yyyy-MM-dd"))
            : new QueryDefinition("SELECT TOP @take * FROM c WHERE c.pk = @pk AND c.hideFromLeaderboard = false AND c.xp > 0 ORDER BY c.xp DESC");
        query = query.WithParameter("@take", take).WithParameter("@pk", UserDoc.Partition);

        var users = new List<UserDoc>();
        using var iterator = container.GetItemQueryIterator<UserDoc>(query,
            requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(UserDoc.Partition) });
        while (iterator.HasMoreResults)
        {
            users.AddRange(await iterator.ReadNextAsync(ct));
        }
        return users;
    }

    public async Task<LeaderboardDoc?> GetLeaderboardAsync(string id, CancellationToken ct = default)
    {
        try
        {
            return (await container.ReadItemAsync<LeaderboardDoc>(id, new PartitionKey(LeaderboardDoc.Partition), cancellationToken: ct)).Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public Task SaveLeaderboardAsync(LeaderboardDoc leaderboard, CancellationToken ct = default) =>
        container.UpsertItemAsync(leaderboard, new PartitionKey(LeaderboardDoc.Partition), cancellationToken: ct);
}
