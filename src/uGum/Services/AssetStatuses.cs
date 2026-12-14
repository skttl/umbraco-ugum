using Microsoft.Extensions.Caching.Memory;
using uGum.Enums;

namespace uGum.Services;

internal static class AssetStatuses
{
    private static readonly MemoryCache Cache = new(new MemoryCacheOptions { SizeLimit = 4096 });
    private static readonly SemaphoreSlim[] Gates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private static SemaphoreSlim Gate(string id) => Gates[(uint)id.GetHashCode() % Gates.Length];

    internal static async Task Invalidate(string id)
    {
        var gate = Gate(id);
        await gate.WaitAsync();
        try { Cache.Remove(id); }
        finally { gate.Release(); }
    }

    internal static async Task<AssetStatus> Get(IGumletService service, string id, CancellationToken token)
    {
        if (Cache.TryGetValue(id, out AssetStatus status)) return status;
        var gate = Gate(id);
        await gate.WaitAsync(token);
        try
        {
            if (Cache.TryGetValue(id, out status)) return status;
            var asset = await service.GetAsset(id, token);
            if (asset == null) return AssetStatus.NotFound;
            status = asset.Status?.ToLowerInvariant() switch
            {
                "created" or "pre-queued" or "upload-pending" or "uploaded" or "queued" or
                "downloading" or "downloaded" or "processing" or "processed" or
                "stream-ready" or "repackaging" => AssetStatus.Preparing,
                "errored" or "error" => AssetStatus.Errored,
                "ready" => AssetStatus.Ready,
                _ => AssetStatus.Unknown,
            };
            var seconds = status switch { AssetStatus.Ready => 600, AssetStatus.Errored => 30, _ => 4 };
            return Cache.Set(id, status, new MemoryCacheEntryOptions().SetSize(1)
                .SetAbsoluteExpiration(TimeSpan.FromSeconds(seconds)));
        }
        finally { gate.Release(); }
    }
}
