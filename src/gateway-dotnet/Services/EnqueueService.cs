using System.Text.Json;
using StackExchange.Redis;

public interface IEnqueueService
{
    Task<Result<long>> EnqueueAsync(ChunkJob job);
}

public sealed class EnqueueService(IConnectionMultiplexer redis) : IEnqueueService
{
    public async Task<Result<long>> EnqueueAsync(ChunkJob job)
    {
        var payload = JsonSerializer.Serialize(job);
        var length = await redis.GetDatabase().ListRightPushAsync("chunk-jobs", payload);
        return Result<long>.Success(length);
    }
}