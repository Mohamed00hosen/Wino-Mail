using System;
using System.Text;
using Wino.Mail.Rendering;
using Wino.Tuval.Primitives;
using Windows.UI;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>The initials and colour of a reply bubble's sender; no contact lookup or avatar download.</summary>
internal static class ReplyPictureLoader
{
    private static readonly Color[] Palette =
    [
        FromRgb(0xE7, 0x4C, 0x3C), FromRgb(0xC0, 0x39, 0x2B),
        FromRgb(0x9B, 0x59, 0xB6), FromRgb(0x8E, 0x44, 0xAD),
        FromRgb(0x34, 0x98, 0xDB), FromRgb(0x29, 0x80, 0xB9),
        FromRgb(0x16, 0xA0, 0x85), FromRgb(0x27, 0xAE, 0x60),
        FromRgb(0x00, 0x79, 0x6B), FromRgb(0xE6, 0x7E, 0x22),
        FromRgb(0xD3, 0x54, 0x00), FromRgb(0x66, 0x33, 0x99),
        FromRgb(0x3F, 0x51, 0xB5), FromRgb(0xE9, 0x1E, 0x63),
        FromRgb(0x7F, 0x8C, 0x8D), FromRgb(0x79, 0x55, 0x48)
    ];

    // Personal build: initials-only reply pictures that match WinoContactPicture's fallback.
    internal static ReplyPicture Create(string? name, string? address, byte[]? image)
    {
        var color = GetBackgroundColor(name, address);
        return new ReplyPicture(GetInitials(name, address), new Rgba(color.R, color.G, color.B, 255), image);
    }

    private static Color GetBackgroundColor(string? name, string? address)
    {
        var key = string.IsNullOrWhiteSpace(name) ? address?.Trim().ToLowerInvariant() ?? string.Empty : name.Trim();
        return Palette[Fnv1aHash(key.ToLowerInvariant()) % (uint)Palette.Length];
    }

    private static string GetInitials(string? name, string? address)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            var initials = new StringBuilder(2);

            foreach (var part in name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var letter = GetFirstLetterOrDigit(part);
                if (letter is null)
                    continue;

                initials.Append(letter);
                if (initials.Length == 2)
                    break;
            }

            if (initials.Length > 0)
                return initials.ToString().ToUpperInvariant();
        }

        return GetFirstLetterOrDigit(address?.Trim())?.ToUpperInvariant() ?? "?";
    }

    private static string? GetFirstLetterOrDigit(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;

        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune))
                return rune.ToString();
        }

        return null;
    }

    private static uint Fnv1aHash(string value)
    {
        var hash = 2166136261u;

        foreach (var character in value)
        {
            hash ^= character;
            hash *= 16777619u;
        }

        return hash;
    }

    private static Color FromRgb(byte r, byte g, byte b) => Color.FromArgb(255, r, g, b);
}
