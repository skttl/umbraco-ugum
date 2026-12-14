using System.Text.Json;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.IO;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;
using Umbraco.Extensions;
using uGum.Models;
using uGum.Services;

namespace uGum.NotificationHandlers;

public abstract class NotificationHandlerBase
{
    protected SyncStore? Store { get; init; }
    private readonly Dictionary<Guid, string?> _aliases = [];

    protected async Task ProcessBatch(IEnumerable<IContentBase> nodes,
        Func<IContentBase, Task<bool>> process, CancellationToken token)
    {
        _aliases.Clear();
        foreach (var node in nodes)
        {
            token.ThrowIfCancellationRequested();
            await process(node);
        }
    }

    private readonly ILogger<NotificationHandlerBase> _logger;
    private readonly IDataTypeService _dataTypeService;
    private readonly IGumletService _gumletService;
    private readonly MediaFileManager _mediaFileManager;

    public NotificationHandlerBase(
        ILogger<NotificationHandlerBase> logger,
        IDataTypeService dataTypeService,
        IGumletService gumletService,
        MediaFileManager mediaFileManager)
    {
        _logger = logger;
        _dataTypeService = dataTypeService;
        _gumletService = gumletService;
        _mediaFileManager = mediaFileManager;
    }

    public async Task<bool> TryDeleteSyncedUploadFilesFromGumlet(IContentBase node)
    {
        try
        {
            return await DeleteSyncedUploadFilesFromGumlet(node);
        }
        catch
        {
            _logger.LogError(
                "An error occurred while deleting synced upload files from Gumlet for content with ID {ContentId}",
                node.Id
            );
            return false;
        }
    }

    public async Task<bool> TrySyncUploadFilesToGumlet(IContentBase node)
    {
        try
        {
            return await SyncUploadFilesToGumlet(node);
        }
        catch
        {
            _logger.LogError(
                "An error occurred while syncing upload files to Gumlet for content with ID {ContentId}",
                node.Id
            );
            return false;
        }
    }

    /// <summary>
    /// Syncs upload files to Gumlet when the content has uGum sync properties.
    /// </summary>
    /// <param name="node"></param>
    /// <returns>boolean indicating if any changes were made</returns>
    public async Task<bool> SyncUploadFilesToGumlet(IContentBase node)
    {
        var isUpdated = false;

        var gumletSyncProperties = node.Properties.Where(x =>
            x.PropertyType.PropertyEditorAlias == Constants.PropertyEditorSchema
        );

        foreach (var gumletSyncProperty in gumletSyncProperties)
        {
            var key = gumletSyncProperty.PropertyType.DataTypeKey;
            if (!_aliases.TryGetValue(key, out var uploadPropertyAlias))
            {
                var dataType = await _dataTypeService.GetAsync(key);
                uploadPropertyAlias = dataType?.ConfigurationData.TryGetValue(Constants.UploadPropertyAlias, out var alias) == true
                    ? alias as string : null;
                _aliases[key] = uploadPropertyAlias;
            }
            if (string.IsNullOrWhiteSpace(uploadPropertyAlias)) continue;

            var existingStringValue = node.GetValue<string>(gumletSyncProperty.Alias);

            var existingValue =
                existingStringValue.IsNullOrWhiteSpace() is false
                && existingStringValue.StartsWith("{")
                    ? JsonSerializer.Deserialize<GumletValue>(existingStringValue)
                    : null;

            var src = node.GetValue<string>(uploadPropertyAlias);
            if (!node.IsPropertyDirty(uploadPropertyAlias) && existingValue?.Src == src
                && !(existingValue?.JobId is Guid job && Store?.Result(job)?.Failed == true))
                continue;

            GumletValue? next = null;
            if (Store != null)
            {
                next = Store.Schedule(node, gumletSyncProperty.Alias, uploadPropertyAlias, src, existingValue);
            }
            else
            {
                // Preserve direct invocation through the original handler constructors.
                if (!string.IsNullOrWhiteSpace(src))
                {
                    var (asset, hash) = await SyncWorker.Upload(_mediaFileManager, _gumletService, node,
                        uploadPropertyAlias, existingValue ?? new GumletValue(), default);
                    if (asset == null) continue;
                    if (asset.Output?.PlaybackUrl == null)
                        asset = await _gumletService.GetAsset(asset.AssetId!) ?? throw new InvalidOperationException();
                    next = new GumletValue { Src = src, GumletAssetId = asset.AssetId,
                        PlaybackUrl = asset.Output?.PlaybackUrl, Sha256 = hash };
                }
                if (!string.IsNullOrWhiteSpace(existingValue?.GumletAssetId))
                    await _gumletService.DeleteAsset(existingValue.GumletAssetId);
            }
            node.SetValue(gumletSyncProperty.Alias, next == null ? null : JsonSerializer.Serialize(next));
            isUpdated = true;
        }

        return isUpdated;
    }

    /// <summary>
    /// Deletes the files from Gumlet if the content has any uGum sync properties.
    /// </summary>
    /// <param name="node"></param>
    /// <returns>boolean indicating if any changes were made</returns>
    public async Task<bool> DeleteSyncedUploadFilesFromGumlet(IContentBase node)
    {
        var isUpdated = false;

        var gumletSyncProperties = node.Properties.Where(x =>
            x.PropertyType.PropertyEditorAlias == Constants.PropertyEditorSchema
        );

        foreach (var gumletSyncProperty in gumletSyncProperties)
        {
            var existingStringValue = node.GetValue<string>(gumletSyncProperty.Alias);

            var existingValue =
                existingStringValue.IsNullOrWhiteSpace() is false
                && existingStringValue.StartsWith("{")
                    ? JsonSerializer.Deserialize<GumletValue>(existingStringValue)
                    : null;

            if (existingValue is null || (existingValue.JobId == null && existingValue.GumletAssetId.IsNullOrWhiteSpace()))
            {
                continue;
            }

            if (Store != null) Store.Schedule(node, gumletSyncProperty.Alias, "", null, existingValue);
            else if (existingValue.GumletAssetId != null) await _gumletService.DeleteAsset(existingValue.GumletAssetId);
            node.SetValue(gumletSyncProperty.Alias, null);
            isUpdated = true;
        }

        return isUpdated;
    }

    public static bool ResetGumletValuesWithoutDeleting(IContentBase node)
    {
        var isUpdated = false;

        var gumletSyncProperties = node.Properties.Where(x =>
            x.PropertyType.PropertyEditorAlias == Constants.PropertyEditorSchema
        );

        foreach (var gumletSyncProperty in gumletSyncProperties)
        {
            node.SetValue(gumletSyncProperty.Alias, null);
            isUpdated = isUpdated || node.IsPropertyDirty(gumletSyncProperty.Alias);
        }

        return isUpdated;
    }
}
