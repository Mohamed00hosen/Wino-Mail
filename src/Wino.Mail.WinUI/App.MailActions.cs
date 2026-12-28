using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Mail.ViewModels.Requests;
using Wino.Mail.WinUI.Activation;
using Wino.Services.Interfaces;

namespace Wino.Mail.WinUI;

public partial class App
{
    // Personal build: copy immediately. A failed copy must leave the message unread.
    internal async Task CopyMailCodeAsync(Guid mailId, string code)
    {
        if (string.IsNullOrWhiteSpace(code) || IsShellWindowLocked())
            return;

        var dialogs = Services.GetRequiredService<IMailDialogService>();
        var copied = false;
        try
        {
            var result = await Services.GetRequiredService<IClipboardService>().CopyTextAsync(code);
            if (!result.IsSuccess)
            {
                dialogs.InfoBarMessage(Translator.Intelligence_ActionCopyCode,
                    string.Format(Translator.ClipboardTextCopyFailed_Message, Translator.Intelligence_ActionCopyCode),
                    InfoBarMessageType.Error);
                return;
            }

            copied = true;
            await HandleNotificationResponseAsync(AppNotificationHandler.MarkReadResponse(mailId));
            dialogs.InfoBarMessage(Translator.Intelligence_ActionCopyCode_Copied, string.Empty, InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Mail code action failed for {MailId}. Copied: {Copied}", mailId, copied);
            dialogs.InfoBarMessage(copied ? Translator.MailOperation_MarkAsRead : Translator.Intelligence_ActionCopyCode,
                Translator.Info_ReviewUnknownErrorTitle, InfoBarMessageType.Error);
        }
    }

    private bool _markingAllRead;

    // Personal build: run from the tray without opening the window or asking for confirmation.
    private async Task MarkAllReadFromTrayAsync()
    {
        if (_markingAllRead || !_hasConfiguredAccounts)
            return;

        _markingAllRead = true;
        try
        {
            using var actionScope = Services.GetRequiredService<IAppLockService>().AllowActionsWhileLocked();

            var unread = await LoadUnreadSnapshotAsync();
            if (unread.Count == 0)
                return;

            var coordinator = Services.GetRequiredService<WinoRequestCoordinator>();
            var requestProcessor = Services.GetRequiredService<IWinoRequestProcessor>();
            var synchronizationManager = Services.GetRequiredService<ISynchronizationManager>();
            var notificationBuilder = Services.GetRequiredService<INotificationBuilder>();

            foreach (var group in unread.GroupBy(MailConversationIdentity.AccountId))
            {
                var answered = await coordinator.AnswerMailOperationAsync(
                    new MailOperationPreperationRequest(MailOperation.MarkAsRead, group.ToList()));
                if (answered is null)
                    continue;

                var requests = await requestProcessor.PrepareRequestsAsync(answered);
                if (requests is null || requests.Count == 0)
                    continue;

                foreach (var request in requests)
                    await synchronizationManager.QueueRequestAsync(request, group.Key, triggerSynchronization: false, allowUndo: false);

                var result = await synchronizationManager.SynchronizeMailAsync(new MailSynchronizationOptions
                {
                    AccountId = group.Key,
                    Type = MailSynchronizationType.ExecuteRequests
                });
                Log.Information("Tray mark all as read ran for account {AccountId}: {State}", group.Key, result.CompletedState);
            }

            await notificationBuilder.UpdateTaskbarIconBadgeAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Marking all mail as read from the tray failed.");
        }
        finally
        {
            _markingAllRead = false;
        }
    }

    private async Task<List<MailCopy>> LoadUnreadSnapshotAsync()
    {
        var accounts = await Services.GetRequiredService<IAccountService>().GetAccountsAsync();
        var folders = Services.GetRequiredService<IFolderService>();
        var mail = Services.GetRequiredService<IMailService>();
        var unread = new List<MailCopy>();
        foreach (var account in accounts.Where(account => account.IsMailAccessGranted))
        {
            var selectable = (await folders.GetFoldersAsync(account.Id)).Where(folder => folder.IsSelectable).ToList();
            if (selectable.Count == 0)
                continue;

            var options = new MailListInitializationOptions(selectable, FilterOptionType.Unread, SortingOptionType.ReceiveDate,
                CreateThreads: false, IsFocusedOnly: null, SearchQuery: string.Empty, Take: 100)
            {
                ExcludeDrafts = true,
                VirtualFolder = new VirtualFolderQuery(MailFilterMatchMode.All, Array.Empty<VirtualFolderCondition>(),
                    new[] { account.Id }, IncludeJunkDeletedDrafts: true)
            };

            MailFetchCursor? cursor = null;
            do
            {
                var page = await mail.FetchMailPageAsync(options, cursor);
                unread.AddRange(page.Items.Where(item => !item.IsRead && !item.IsDraft));
                cursor = page.HasMore ? page.NextCursor : null;
            } while (cursor != null);
        }

        return unread.DistinctBy(MailConversationIdentity.MessageKey).ToList();
    }
}
