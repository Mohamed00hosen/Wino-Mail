#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Resolves a one-time code from the local header, a small cached MIME file, or a bounded
/// provider body read. Codes stay in a small in-process positive cache; nothing is logged or saved.
/// </summary>
public interface IVerificationCodeResolver
{
    string? GetCached(MailCopy mail);

    string? ResolveHeader(MailCopy mail);

    void Remember(MailCopy mail, string? code);

    Task<string?> ResolveLocalAsync(MailCopy mail, CancellationToken cancellationToken = default);

    Task<string?> ResolveAsync(MailCopy mail, bool allowRemote, CancellationToken cancellationToken = default);
}

// Personal build: tells visible, already-realized OTP rows that a body code is now cached.
public sealed record VerificationCodeAvailable(Guid AccountId, Guid FileId);
