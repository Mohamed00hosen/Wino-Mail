#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Misc;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.MimeStorage;
using Wino.Mail.Contracts.Content;
using Wino.Services.Extensions;
using Wino.Services.Interfaces;
using MailBodyLocator = Wino.Core.Domain.Models.Intelligence.MailBodyLocator;

namespace Wino.Services;

// Personal build: shared positive cache and resolver for OTP buttons in the list and notifications.
public sealed class VerificationCodeResolver : IVerificationCodeResolver
{
    private const int MaxCacheEntries = 128;
    private const long MaxMessageBytes = 128 * 1024;

    private readonly IMimeFileService _mimeFileService;
    private readonly ISynchronizerFactory _synchronizers;
    private readonly IMessenger _messenger;
    private readonly object _cacheLock = new();
    private readonly Dictionary<(Guid AccountId, Guid FileId), string> _cache = new();
    private readonly Queue<(Guid AccountId, Guid FileId)> _cacheOrder = new();
    private readonly ConcurrentDictionary<(Guid AccountId, Guid FileId), Lazy<Task<LocalMimeLookup>>> _localReads = new();
    private readonly SemaphoreSlim _remoteFetchSlots = new(2, 2);

    public VerificationCodeResolver(IMimeFileService mimeFileService, ISynchronizerFactory synchronizers, IMessenger messenger)
    {
        _mimeFileService = mimeFileService;
        _synchronizers = synchronizers;
        _messenger = messenger;
    }

    public string? GetCached(MailCopy mail)
    {
        if (mail is null || mail.IsDraft)
            return null;

        var key = KeyOf(mail);
        return key != default && TryGetCached(key, out var code) ? code : null;
    }

    public string? ResolveHeader(MailCopy mail)
    {
        if (mail is null || mail.IsDraft)
            return null;

        var key = KeyOf(mail);
        if (key != default && TryGetCached(key, out var cached))
            return cached;

        var code = VerificationCodeExtractor.FromHeader(mail.Subject, mail.PreviewText);
        if (code is not null && key != default)
            Remember(key, code, notify: false);

        return code;
    }

    public void Remember(MailCopy mail, string? code)
    {
        if (mail is null || mail.IsDraft || string.IsNullOrWhiteSpace(code))
            return;

        var key = KeyOf(mail);
        if (key != default)
            Remember(key, code, notify: true);
    }

    public Task<string?> ResolveLocalAsync(MailCopy mail, CancellationToken cancellationToken = default)
        => ResolveAsync(mail, allowRemote: false, cancellationToken);

    public async Task<string?> ResolveAsync(MailCopy mail, bool allowRemote, CancellationToken cancellationToken = default)
    {
        if (mail is null || mail.IsDraft)
            return null;

        if (ResolveHeader(mail) is { } headerCode)
            return headerCode;

        if (!VerificationCodeExtractor.HasStrongHint(mail.Subject, mail.PreviewText))
            return null;

        var key = KeyOf(mail);
        if (key == default || cancellationToken.IsCancellationRequested)
            return null;

        var subject = mail.Subject;
        try
        {
            var lazy = _localReads.GetOrAdd(key, lookupKey =>
                new Lazy<Task<LocalMimeLookup>>(() => ReadLocalAndCleanupAsync(lookupKey, subject), LazyThreadSafetyMode.ExecutionAndPublication));
            var local = await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (local.Code is not null)
                return local.Code;

            if (local.HasMime || !allowRemote)
                return null;

            return await ResolveRemoteAsync(mail, key.AccountId, key.FileId, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
    }

    private async Task<LocalMimeLookup> ReadLocalAndCleanupAsync((Guid AccountId, Guid FileId) key, string? subject)
    {
        try
        {
            // Personal build: file IO always runs off the caller thread.
            return await Task.Run(() => ReadLocalMimeAsync(key.AccountId, key.FileId, subject)).ConfigureAwait(false);
        }
        catch
        {
            return new LocalMimeLookup(HasMime: true, Code: null);
        }
        finally
        {
            _localReads.TryRemove(key, out _);
        }
    }

    private async Task<LocalMimeLookup> ReadLocalMimeAsync(Guid accountId, Guid fileId, string? subject)
    {
        try
        {
            var hasMime = await _mimeFileService.IsMimeExistAsync(accountId, fileId).ConfigureAwait(false);
            if (!hasMime)
                return new LocalMimeLookup(HasMime: false, Code: null);

            var resourcePath = await _mimeFileService.GetMimeResourcePathAsync(accountId, fileId).ConfigureAwait(false);
            var fileInfo = new FileInfo(Path.Combine(resourcePath, MimeStoragePaths.MessageFileName));
            if (!fileInfo.Exists)
                return new LocalMimeLookup(HasMime: false, Code: null);

            if (fileInfo.Length > MaxMessageBytes)
                return new LocalMimeLookup(HasMime: true, Code: null);

            var mime = await _mimeFileService.GetMimeMessageInformationAsync(fileId, accountId).ConfigureAwait(false);
            using var message = mime.MimeMessage;
            var textBody = message.TextBody;
            var code = VerificationCodeExtractor.FromHeader(subject, textBody);
            if (code is null)
            {
                var htmlBody = message.HtmlBody;
                if (!string.IsNullOrWhiteSpace(htmlBody))
                    code = VerificationCodeExtractor.FromHeader(subject, MailHtmlText.ToReadableText(htmlBody));
            }

            if (code is not null)
                Remember((accountId, fileId), code, notify: true);

            return new LocalMimeLookup(HasMime: true, Code: code);
        }
        catch
        {
            return new LocalMimeLookup(HasMime: true, Code: null);
        }
    }

    private async Task<string?> ResolveRemoteAsync(MailCopy mail, Guid accountId, Guid fileId, CancellationToken cancellationToken)
    {
        if (mail.MessageSize is not > 0 || mail.MessageSize > MaxMessageBytes)
            return null;

        var account = mail.AssignedAccount;
        var folder = mail.AssignedFolder;
        if (account is null || folder is null || string.IsNullOrWhiteSpace(mail.Id))
            return null;

        var uidValidity = mail.ImapUidValidity == 0 ? folder.UidValidity : mail.ImapUidValidity;
        var remoteMessageId = RemoteMessageIdentity.TryCreate(
            account.ProviderType,
            mail.Id,
            folder.RemoteFolderId,
            uidValidity,
            mail.ImapUid);
        if (remoteMessageId is null)
            return null;

        var locator = new MailBodyLocator(
            remoteMessageId,
            folder.RemoteFolderId ?? string.Empty,
            mail.ImapUid,
            uidValidity,
            mail.Id);
        if (cancellationToken.IsCancellationRequested || !_remoteFetchSlots.Wait(0))
            return null;

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var synchronizer = await _synchronizers.GetAccountSynchronizerAsync(accountId).ConfigureAwait(false);
            if (synchronizer is not ISemanticMailBodySynchronizer bodySynchronizer)
                return null;

            var content = await bodySynchronizer.GetSemanticBodyAsync(locator, linked.Token).ConfigureAwait(false);
            if (linked.IsCancellationRequested || content?.Body is not { } body)
                return null;

            // Personal build: only the visible text part is read; attachments are ignored.
            var text = body.Format == MailBodyFormat.Html
                ? MailHtmlText.ToReadableText(body.Content)
                : body.Content;
            if (string.IsNullOrWhiteSpace(text) || Encoding.UTF8.GetByteCount(text) > MaxMessageBytes)
                return null;

            var code = VerificationCodeExtractor.FromHeader(mail.Subject, text);
            if (code is not null)
                Remember((accountId, fileId), code, notify: true);

            return code;
        }
        catch
        {
            return null;
        }
        finally
        {
            _remoteFetchSlots.Release();
        }
    }

    private static (Guid AccountId, Guid FileId) KeyOf(MailCopy? mail)
    {
        var accountId = mail?.AssignedAccount?.Id ?? Guid.Empty;
        if (accountId == Guid.Empty)
            accountId = mail?.AssignedFolder?.MailAccountId ?? Guid.Empty;
        var fileId = mail?.FileId ?? Guid.Empty;
        return accountId != Guid.Empty && fileId != Guid.Empty ? (accountId, fileId) : default;
    }

    private bool TryGetCached((Guid AccountId, Guid FileId) key, out string? code)
    {
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(key, out var cached))
            {
                code = cached;
                return true;
            }

            code = null;
            return false;
        }
    }

    private void Remember((Guid AccountId, Guid FileId) key, string? code, bool notify)
    {
        if (key == default || string.IsNullOrWhiteSpace(code))
            return;

        var changed = false;
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(key, out var existing))
            {
                if (string.Equals(existing, code, StringComparison.Ordinal))
                    return;

                _cache[key] = code;
                changed = true;
            }
            else
            {
                while (_cache.Count >= MaxCacheEntries && _cacheOrder.Count > 0)
                {
                    var oldest = _cacheOrder.Dequeue();
                    _cache.Remove(oldest);
                }

                _cache[key] = code;
                _cacheOrder.Enqueue(key);
                changed = true;
            }
        }

        if (changed && notify)
            _messenger.Send(new VerificationCodeAvailable(key.AccountId, key.FileId));
    }

    private readonly record struct LocalMimeLookup(bool HasMime, string? Code);
}
