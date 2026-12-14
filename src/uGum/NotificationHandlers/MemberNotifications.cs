using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.IO;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.Services;
using Umbraco.Extensions;
using uGum.Services;

namespace uGum.NotificationHandlers;

public class MemberNotifications
    : NotificationHandlerBase,
        INotificationAsyncHandler<MemberDeletedNotification>,
        INotificationAsyncHandler<MemberSavingNotification>
{
    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public MemberNotifications(
        ILogger<MemberNotifications> logger,
        IDataTypeService dataTypeService,
        IGumletService gumletService,
        MediaFileManager mediaFileManager,
        SyncStore store
    ) : this(logger, dataTypeService, gumletService, mediaFileManager) => Store = store;

    public MemberNotifications(
        ILogger<MemberNotifications> logger,
        IDataTypeService dataTypeService,
        IGumletService gumletService,
        MediaFileManager mediaFileManager
    )
        : base(logger, dataTypeService, gumletService, mediaFileManager) { }

    public Task HandleAsync(
        MemberDeletedNotification notification,
        CancellationToken cancellationToken
    ) => ProcessBatch(notification.DeletedEntities, TryDeleteSyncedUploadFilesFromGumlet, cancellationToken);

    public async Task HandleAsync(
        MemberSavingNotification notification,
        CancellationToken cancellationToken
    ) => await ProcessBatch(notification.SavedEntities, TrySyncUploadFilesToGumlet, cancellationToken);
}
