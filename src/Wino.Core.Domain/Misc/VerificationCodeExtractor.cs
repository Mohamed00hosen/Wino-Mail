#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Wino.Core.Domain.Misc;

/// <summary>
/// Pulls the one-time code out of a message body.
/// Classification reports that a message carries a code, but not the code itself, so the card
/// reads it here when the user asks for it rather than storing another copy of the
/// message content.
/// </summary>
public static partial class VerificationCodeExtractor
{
    /// <summary>How far from the keyword a candidate token may sit and still belong to it.</summary>
    private const int ContextWindow = 80;

    // Leave room for the whole token (including separators) and its boundary.
    // Only the nearest edge of the match has to be within ContextWindow.
    private const int ScanLength = ContextWindow + 32;

    // Personal build: match common Arabic and English verification phrases without scanning the whole body for numbers.
    [GeneratedRegex(@"\b(?:get back into your account|regain access to your account|recover (?:access to )?your account|account recovery|restore (?:access to )?your account|verify your (?:identity|account|email)|confirm your (?:identity|account|email|sign[- ]?in)|verification code|confirmation code|security code|access code|login code|sign[- ]?in code|one[- ]?time (?:code|password|passcode)?|two[- ]?factor|authentication|authenticate|verification|verify|confirmation|security|one[- ]?time|access|login|log[- ]?in|sign[- ]?in|passcode|password|otp|pin|2fa|mfa|code|reset|recover|restore|تأكيد الهوية|التحقق من الهوية|تأكيد الحساب|رمز التحقق|رمز الأمان|رمز الدخول|رمز الاسترداد|رمز التأكيد|كود التحقق|كود التأكيد|كود الدخول|رمز مؤقت|رمز لمرة واحدة|إعادة تعيين كلمة المرور|كلمة المرور المؤقتة|التحقق الثنائي|التحقق بخطوتين|تسجيل الدخول|الدخول للحساب|رمزك|رمز|الرمز|كودك|كود|الكود|التحقق|تحقق|الدخول|التأكيد|المصادقة|المرور المؤقتة|الأمان)\b|(?:ال)?(?:دخول|استرداد|إسترداد|استعادة|إستعادة)\s+(?:إلى\s+|ل)?(?:ال)?حساب(?:ك|كم|ها|ه)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KeywordRegex();

    // Personal build: only explicit verification, recovery, code, OTP or passcode signals count as strong.
    [GeneratedRegex(@"\b(?:get back into your account|regain access to your account|recover (?:access to )?your account|account recovery|restore (?:access to )?your account|verify your (?:identity|account|email)|confirm your (?:identity|account|email)|verification code|confirmation code|security code|access code|login code|sign[- ]?in code|authentication code|recovery code|reset code|two[- ]?factor code|2fa code|mfa code|one[- ]?time (?:code|password|passcode)|passcode|otp|verification|reset (?:your )?password|password reset|تأكيد الهوية|التحقق من الهوية|تأكيد الحساب|رمز التحقق|رمز الأمان|رمز الدخول|رمز الاسترداد|رمز التأكيد|رمز مؤقت|رمز لمرة واحدة|رمز المصادقة|كود التحقق|كود التأكيد|كود الدخول|كود الأمان|كود الاسترداد|كود المصادقة|إعادة تعيين كلمة المرور|كلمة المرور المؤقتة|التحقق الثنائي|التحقق بخطوتين|التحقق)\b|(?:ال)?(?:استرداد|إسترداد|استعادة|إستعادة)\s+(?:ال)?حساب(?:ك|كم|ها|ه)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StrongRegex();

    // Recognize explicit grouping patterns so "123456 10 minutes" doesn't turn into an eight-digit code.
    private const string Gap = @"(?:[\p{Zs}\t\u200B\u200E\u200F]+|-)";

    [GeneratedRegex(@"(?<![A-Za-z\d])(?:\d{3}" + Gap + @"\d{3}|\d{4}" + Gap + @"\d{4}|\d{2}(?:" + Gap + @"\d{2}){1,3}|\d(?:" + Gap + @"\d){3,7}|\d{4,8}|[A-Za-z0-9]{5,8})(?![A-Za-z\d])",
        RegexOptions.CultureInvariant)]
    private static partial Regex CandidateRegex();

    // Personal build: some IMAP servers glue preview blocks together ("code362985If").
    [GeneratedRegex(@"(?<=[a-z]{3})(?=\d{4,8}(?!\d))", RegexOptions.CultureInvariant)]
    private static partial Regex GluedWordBoundaryRegex();

    [GeneratedRegex(@"(?<=\d{4,8})(?=[A-Z][a-z])", RegexOptions.CultureInvariant)]
    private static partial Regex GluedSentenceBoundaryRegex();

    [GeneratedRegex(@"^\d{4,}[A-Za-z]+$", RegexOptions.CultureInvariant)]
    private static partial Regex GluedDigitsThenLettersRegex();

    [GeneratedRegex(@"^\d(?:" + Gap + @"\d){3,7}$",
        RegexOptions.CultureInvariant)]
    private static partial Regex SingleDigitGroupingRegex();

    [GeneratedRegex(@"(?:\d" + Gap + @")$",
        RegexOptions.CultureInvariant)]
    private static partial Regex LeadingContinuationRegex();

    [GeneratedRegex(@"^" + Gap + @"\d",
        RegexOptions.CultureInvariant)]
    private static partial Regex TrailingContinuationRegex();

    [GeneratedRegex(@"(?<!\d)(?:(?:19|20)\d{2}[-/.](?:0?[1-9]|1[0-2])[-/.](?:0?[1-9]|[12]\d|3[01])|(?:0?[1-9]|[12]\d|3[01])[-/.](?:0?[1-9]|1[0-2])[-/.](?:19|20)?\d{2}|(?:0?[1-9]|1[0-2])[-/.](?:0?[1-9]|[12]\d|3[01])[-/.](?:19|20)?\d{2}|(?:19|20)\d{2}(?:0[1-9]|1[0-2])(?:0[1-9]|[12]\d|3[01])|(?:0[1-9]|[12]\d|3[01])(?:0[1-9]|1[0-2])(?:19|20)\d{2}|(?:0[1-9]|1[0-2])(?:0[1-9]|[12]\d|3[01])(?:19|20)\d{2}|(?:19|20)\d{2}\s+(?:0?[1-9]|1[0-2])\s+(?:0?[1-9]|[12]\d|3[01])|(?:0?[1-9]|[12]\d|3[01])\s+(?:0?[1-9]|1[0-2])\s+(?:19|20)\d{2})(?!\d)",
        RegexOptions.CultureInvariant)]
    private static partial Regex DateRegex();

    [GeneratedRegex(@"(?:[A-Za-z][A-Za-z0-9+.-]*://|www\.)[^\s<>""']+|\b(?:[A-Za-z0-9-]+\.)+[A-Za-z]{2,}(?:/[^\s<>""']*)?|mailto:[^\s<>""']+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?:^|[^\p{L}\p{N}])(?:order|invoice|ref(?:erence)?|tracking|transaction|booking|ticket|case|request|call|phone|tel(?:ephone)?|mobile|whatsapp|amount|total|price|cost|payment|balance|zip|postal)(?:\s*(?:id|number|no\.?|#))?\s*[:#=-]?\s*(?:\+\d{1,3}[\s.-]*)?(?:[A-Za-z]{1,6}[-_]?)?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnrelatedNumberContextRegex();

    [GeneratedRegex(@"(?:\+\d{1,3}[\s.-]*)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex PhonePrefixRegex();

    // A service may put the keyword in the subject and just the digits in the first preview line.
    public static string? FromHeader(string? subject, string? preview)
    {
        if (TryExtract(subject) is { } subjectCode)
            return subjectCode;
        if (TryExtract(preview) is { } previewCode)
            return previewCode;
        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(preview))
            return null;

        if (preview.Any(char.IsDigit) && LastKeywordEnd(subject) is { } subjectKeywordEnd)
        {
            var trailingSubject = subject.Length - subjectKeywordEnd;
            if (trailingSubject < ContextWindow)
            {
                var previewExcluded = GetExcludedRanges(preview);
                if (CandidateAfter(preview, 0, trailingSubject, StrongRegex().IsMatch(subject), previewExcluded).Code is { } previewCross)
                    return previewCross;
            }
        }

        if (subject.Any(char.IsDigit) && FirstKeywordStart(preview) is { } previewKeywordStart &&
            previewKeywordStart < ContextWindow)
        {
            var subjectExcluded = GetExcludedRanges(subject);
            if (CandidateBefore(subject, subject.Length, previewKeywordStart, StrongRegex().IsMatch(preview), subjectExcluded).Code is { } subjectCross)
                return subjectCross;
        }

        return null;
    }

    /// <summary>Whether the subject or preview carries an explicit verification signal worth looking into the body for.</summary>
    public static bool HasStrongHint(string? subject, string? preview)
        => StrongRegex().IsMatch(subject ?? string.Empty) || StrongRegex().IsMatch(preview ?? string.Empty);

    /// <summary>The code, or null when the body does not state one near a code keyword.</summary>
    public static string? TryExtract(string? body)
    {
        if (string.IsNullOrWhiteSpace(body) || !body.Any(char.IsDigit))
            return null;

        if (TryExtractCore(body) is { } code)
            return code;

        var normalized = NormalizeGluedText(body);
        return string.Equals(normalized, body, StringComparison.Ordinal) ? null : TryExtractCore(normalized);
    }

    private static string? TryExtractCore(string body)
    {
        var keywords = KeywordRegex().Matches(body);
        if (keywords.Count == 0)
            return null;

        var excluded = GetExcludedRanges(body);
        foreach (Match keyword in keywords)
        {
            // A code usually follows its keyword ("your code is 123456"), but it can precede
            // it just as often ("123456 is your verification code"), so both sides are read.
            var afterStart = keyword.Index + keyword.Length;
            var left = CandidateBefore(body, keyword.Index, 0, strongExternal: false, excluded);
            var right = CandidateAfter(body, afterStart, 0, strongExternal: false, excluded);
            if (left.Code != null || right.Code != null)
                return left.Distance < right.Distance ? left.Code : right.Code;
        }

        return null;
    }

    // Personal build: preview text from some servers joins block elements without whitespace.
    private static string NormalizeGluedText(string body)
    {
        var spaced = GluedWordBoundaryRegex().Replace(body, " ");
        spaced = GluedSentenceBoundaryRegex().Replace(spaced, " ");
        return spaced;
    }

    private static int? LastKeywordEnd(string text)
    {
        int? end = null;
        foreach (Match keyword in KeywordRegex().Matches(text))
            end = end is { } current ? Math.Max(current, keyword.Index + keyword.Length) : keyword.Index + keyword.Length;
        return end;
    }

    private static int? FirstKeywordStart(string text)
    {
        foreach (Match keyword in KeywordRegex().Matches(text))
            return keyword.Index;
        return null;
    }

    private static (string? Code, int Distance) CandidateAfter(string body, int anchor, int extraDistance, bool strongExternal, List<(int Start, int End)> excluded)
    {
        if (anchor < 0 || anchor >= body.Length || extraDistance >= ContextWindow)
            return (null, int.MaxValue);

        var length = Math.Min(ScanLength, body.Length - anchor);
        var text = body.AsSpan(anchor, length);
        foreach (var match in CandidateRegex().EnumerateMatches(text))
        {
            var distance = extraDistance + match.Index;
            if (distance >= ContextWindow)
                break;

            var globalIndex = anchor + match.Index;
            if (IsContinuationBoundary(body, globalIndex) ||
                !TryNormalizeCandidate(body, globalIndex, match.Length, strongExternal, excluded, out var code))
                continue;

            return (code, distance);
        }

        return (null, int.MaxValue);
    }

    private static (string? Code, int Distance) CandidateBefore(string body, int anchor, int extraDistance, bool strongExternal, List<(int Start, int End)> excluded)
    {
        if (anchor <= 0 || anchor > body.Length || extraDistance >= ContextWindow)
            return (null, int.MaxValue);

        var start = Math.Max(0, anchor - ScanLength);
        var text = body.AsSpan(start, anchor - start);
        (string? Code, int Distance) result = (null, int.MaxValue);
        foreach (var match in CandidateRegex().EnumerateMatches(text))
        {
            var globalIndex = start + match.Index;
            var distance = extraDistance + anchor - (globalIndex + match.Length);
            if (distance < 0 || distance >= ContextWindow)
                continue;

            if (IsContinuationBoundary(body, globalIndex) ||
                !TryNormalizeCandidate(body, globalIndex, match.Length, strongExternal, excluded, out var code))
                continue;

            if (distance <= result.Distance)
                result = (code, distance);
        }

        return result;
    }

    private static bool TryNormalizeCandidate(string body, int index, int length, bool strongExternal,
        List<(int Start, int End)> excluded, out string? code)
    {
        code = null;
        var raw = body.Substring(index, length);
        var normalized = NormalizeCode(raw);
        if (normalized == null)
            return false;

        if (GluedDigitsThenLettersRegex().IsMatch(normalized))
            return false;

        if (OverlapsExcluded(index, length, excluded) ||
            ContinuesSingleDigitGrouping(body, index, length, raw))
            return false;

        if (index > 0 && body[index - 1] == '+' && (index == 1 || !char.IsLetterOrDigit(body[index - 2])))
            return false;

        if (IsPartOfDecimal(body, index, length) ||
            HasUnrelatedNumberLabel(body, index) ||
            IsOrderToken(normalized) ||
            (normalized.Any(char.IsAsciiLetterLower) && !strongExternal && !HasStrongContextNear(body, index, length)))
            return false;

        if (IsInsideUrlOrEmail(body, index, length))
            return false;

        code = normalized;
        return true;
    }

    private static List<(int Start, int End)> GetExcludedRanges(string body)
    {
        var ranges = new List<(int Start, int End)>();
        AddRanges(DateRegex(), NormalizeDigitsForMatching(body), ranges);
        return ranges;

        static void AddRanges(Regex regex, string input, List<(int Start, int End)> target)
        {
            foreach (Match match in regex.Matches(input))
                target.Add((match.Index, match.Index + match.Length));
        }
    }

    private static bool ContinuesSingleDigitGrouping(string body, int index, int length, string raw)
    {
        if (!SingleDigitGroupingRegex().IsMatch(raw))
            return false;

        var leftStart = Math.Max(0, index - (ContextWindow + 8));
        if (index > leftStart && LeadingContinuationRegex().IsMatch(body.Substring(leftStart, index - leftStart)))
            return true;

        var rightStart = index + length;
        var rightLength = Math.Min(ContextWindow + 8, body.Length - rightStart);
        return rightLength > 0 && TrailingContinuationRegex().IsMatch(body.Substring(rightStart, rightLength));
    }

    private static bool IsInsideUrlOrEmail(string body, int index, int length)
    {
        const int maxTokenSide = 256;
        var tokenStart = index;
        var leftLimit = Math.Max(0, index - maxTokenSide);
        while (tokenStart > leftLimit && !IsUrlTokenBoundary(body[tokenStart - 1]))
            tokenStart--;
        if (tokenStart > 0 && !IsUrlTokenBoundary(body[tokenStart - 1]))
            return true;

        var tokenEnd = index + length;
        var rightLimit = Math.Min(body.Length, tokenEnd + maxTokenSide);
        while (tokenEnd < rightLimit && !IsUrlTokenBoundary(body[tokenEnd]))
            tokenEnd++;
        if (tokenEnd < body.Length && !IsUrlTokenBoundary(body[tokenEnd]))
            return true;

        var span = body.Substring(tokenStart, tokenEnd - tokenStart);
        var candidateStart = index - tokenStart;
        var candidateEnd = candidateStart + length;
        return OverlapsAnyMatch(UrlRegex(), span, candidateStart, candidateEnd) ||
               OverlapsAnyMatch(EmailRegex(), span, candidateStart, candidateEnd);
    }

    private static bool IsUrlTokenBoundary(char value)
        => char.IsWhiteSpace(value) || value is '<' or '>' or '"' or '\'';

    private static bool OverlapsAnyMatch(Regex regex, string span, int candidateStart, int candidateEnd)
    {
        foreach (Match match in regex.Matches(span))
        {
            if (match.Index < candidateEnd && candidateStart < match.Index + match.Length)
                return true;
        }

        return false;
    }

    private static bool OverlapsExcluded(int index, int length, List<(int Start, int End)> excluded)
    {
        var end = index + length;
        foreach (var (start, excludedEnd) in excluded)
        {
            if (start < end && index < excludedEnd)
                return true;
        }

        return false;
    }

    private static bool IsContinuationBoundary(string body, int index)
        => index >= 2 && body[index - 1] == '-' && char.IsDigit(body[index - 2]);

    private static bool IsPartOfDecimal(string body, int index, int length)
    {
        var end = index + length;
        if (end + 1 < body.Length && (body[end] == '.' || body[end] == ',') && char.IsDigit(body[end + 1]))
            return true;
        return index >= 2 && (body[index - 1] == '.' || body[index - 1] == ',') && char.IsDigit(body[index - 2]);
    }

    private static bool HasUnrelatedNumberLabel(string body, int index)
    {
        var start = Math.Max(0, index - 64);
        var before = body.Substring(start, index - start);
        return UnrelatedNumberContextRegex().IsMatch(before) || PhonePrefixRegex().IsMatch(before);
    }

    private static string NormalizeDigitsForMatching(string body)
    {
        var needsNormalization = false;
        foreach (var c in body)
        {
            if (char.IsDigit(c) && c is < '0' or > '9')
            {
                needsNormalization = true;
                break;
            }
        }

        if (!needsNormalization)
            return body;

        var chars = body.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (char.IsDigit(c) && c is < '0' or > '9')
                chars[i] = (char)('0' + (int)char.GetNumericValue(c));
        }

        return new string(chars);
    }

    private static bool IsOrderToken(string code)
        => code.StartsWith("ORD", StringComparison.OrdinalIgnoreCase) && code.Any(char.IsAsciiDigit);

    private static bool HasStrongContextNear(string body, int index, int length)
    {
        var beforeStart = Math.Max(0, index - ContextWindow);
        if (index > beforeStart && StrongRegex().IsMatch(body.Substring(beforeStart, index - beforeStart)))
            return true;

        var afterStart = index + length;
        var afterEnd = Math.Min(body.Length, afterStart + ContextWindow);
        return afterEnd > afterStart && StrongRegex().IsMatch(body.Substring(afterStart, afterEnd - afterStart));
    }

    private static string? NormalizeCode(string value)
    {
        if (value.Any(char.IsAsciiLetter))
            return value.Any(char.IsAsciiDigit) ? value : null;

        // Normalize spaced groups and both Arabic digit sets for pasting.
        Span<char> digits = stackalloc char[8];
        var length = 0;
        foreach (var c in value)
        {
            if (char.IsDigit(c))
                digits[length++] = (char)('0' + (int)char.GetNumericValue(c));
        }

        if (length == 4 && int.TryParse(digits[..length], out var number) && number is >= 1900 and <= 2200)
            return null;

        return new string(digits[..length]);
    }
}
