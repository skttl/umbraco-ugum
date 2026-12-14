using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using uGum.Configuration;

namespace uGum.Services;

public sealed class GumletService : IGumletService
{
    private readonly HttpClient _client;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly GumletSettings _settings;

    public GumletService(IOptionsMonitor<GumletSettings> options, IHttpClientFactory httpClientFactory)
    {
        _settings = options.CurrentValue;
        _httpClientFactory = httpClientFactory;
        _client = httpClientFactory.CreateClient(nameof(GumletService));
        _client.BaseAddress = new Uri(_settings.ApiBasePath.TrimEnd('/') + "/");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey);
    }

    public async Task<GumletAsset?> GetAsset(string assetId, CancellationToken cancellationToken = default)
    {
        using var response = await _client.GetAsync($"v1/video/assets/{assetId}", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<GumletAsset>(cancellationToken);
    }

    public async Task<GumletAsset> CreateAsset(byte[] bytes, string? title = null, string? creatorId = null, string? externalId = null, CancellationToken cancellationToken = default)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var asset = await Upload(stream, bytes.Length, title, creatorId, externalId, cancellationToken);
        return await GetAsset(asset.AssetId!, cancellationToken)
            ?? throw new InvalidOperationException($"Gumlet asset '{asset.AssetId}' could not be read after upload.");
    }

    internal async Task<GumletAsset> Upload(Stream stream, long length, string? title, string? creatorId,
        string? externalId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(_settings.ApiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(_settings.SourceId);
        var request = new CreateUploadRequest
        {
            SourceId = _settings.SourceId, Format = _settings.Format, Resolution = _settings.Resolution,
            Title = title, Description = creatorId,
            Metadata = string.IsNullOrWhiteSpace(externalId) ? null : new Dictionary<string, string> { ["external_id"] = externalId },
            KeepOriginal = _settings.KeepOriginal,
        };
        using var createResponse = await _client.PostAsJsonAsync("v1/video/assets/upload", request, cancellationToken);
        createResponse.EnsureSuccessStatusCode();
        var asset = await createResponse.Content.ReadFromJsonAsync<GumletAsset>(cancellationToken)
            ?? throw new InvalidOperationException("Gumlet returned an empty asset response.");
        ArgumentException.ThrowIfNullOrWhiteSpace(asset.UploadUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(asset.AssetId);
        using var content = new StreamContent(stream);
        content.Headers.ContentLength = length;
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var client = _httpClientFactory.CreateClient("GumletUpload");
        client.Timeout = TimeSpan.FromMinutes(30);
        try
        {
            using var uploadResponse = await client.PutAsync(asset.UploadUrl, content, cancellationToken);
            uploadResponse.EnsureSuccessStatusCode();
            return asset;
        }
        catch
        {
            try { await DeleteAsset(asset.AssetId, CancellationToken.None); }
            catch (HttpRequestException) { /* Preserve the original upload failure. */ }
            throw;
        }
    }

    public async Task DeleteAsset(string assetId, CancellationToken cancellationToken = default)
    {
        using var response = await _client.DeleteAsync($"v1/video/assets/{assetId}", cancellationToken);
        if (response.StatusCode != System.Net.HttpStatusCode.NotFound) response.EnsureSuccessStatusCode();
        await AssetStatuses.Invalidate(assetId);
    }

    private sealed class CreateUploadRequest
    {
        [JsonPropertyName("source_id")] public string? SourceId { get; init; }
        [JsonPropertyName("format")] public string? Format { get; init; }
        [JsonPropertyName("resolution")] public string[]? Resolution { get; init; }
        [JsonPropertyName("title")] public string? Title { get; init; }
        [JsonPropertyName("description")] public string? Description { get; init; }
        [JsonPropertyName("metadata")] public Dictionary<string, string>? Metadata { get; init; }
        [JsonPropertyName("keep_original")] public bool KeepOriginal { get; init; }
    }
}
