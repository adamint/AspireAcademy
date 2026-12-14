using Grpc.Core;
using Microsoft.Extensions.Caching.Memory;
using System.ClientModel;

sealed class AnswerBudget(CatalogAnswer catalog) : IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 256 });
    private readonly SemaphoreSlim slots = new(int.MaxValue);
    private static readonly TimeProvider Time = TimeProvider.System;
    private static readonly TimeSpan RequestBudget = TimeSpan.FromMilliseconds(2500);

    public async Task<IResult> AskAsync(string? question, HttpContext http)
    {
        if (string.IsNullOrWhiteSpace(question) || question.Length > 300)
            return Results.BadRequest();

        var key = question.Trim();
        if (cache.TryGetValue<Answer>(key, out var cached))
            return Results.Ok(cached);

        if (!await slots.WaitAsync(0, http.RequestAborted))
        {
            http.Response.Headers.RetryAfter = "1";
            return Results.StatusCode(429);
        }

        var expires = Time.GetUtcNow() + RequestBudget;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        deadline.CancelAfter(RequestBudget);
        try
        {
            var answer = await catalog.AskAsync(key, Time, expires, deadline.Token);
            if (answer.ProductIds.Length > 0)
                cache.Set(key, answer, new MemoryCacheEntryOptions().SetSize(1)
                    .SetAbsoluteExpiration(TimeSpan.FromSeconds(30)));
            return Results.Ok(answer);
        }
        catch (Exception ex) when (deadline.IsCancellationRequested && !http.RequestAborted.IsCancellationRequested &&
            ex is OperationCanceledException or RpcException or ClientResultException)
        {
            return Results.StatusCode(504);
        }
        catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested &&
            ex is ClientResultException or RpcException or HttpRequestException)
        {
            return Results.StatusCode(503);
        }
        finally
        {
            slots.Release();
        }
    }

    public void Dispose()
    {
        cache.Dispose();
        slots.Dispose();
    }
}
