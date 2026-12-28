using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Rendering;
using Wino.Mail.WinUI.Controls;
using Wino.Mail.WinUI.Helpers;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>
/// Keeps the reply bubbles of one reader on the user's style, the theme's colours and the time format,
/// and changes the open message when one of them changes.
/// </summary>
internal sealed class ReplyBubblePresenter
{
    private readonly EngineMailMessageReader _reader;
    private readonly ReplyBubblePalette _palette;
    private readonly IPreferencesService _preferencesService;
    private readonly DispatcherQueue _dispatcherQueue;
    private string? _sheet;

    public ReplyBubblePresenter(EngineMailMessageReader reader, ReplyBubblePalette palette, IPreferencesService preferencesService)
    {
        _reader = reader;
        _palette = palette;
        _preferencesService = preferencesService;
        _dispatcherQueue = palette.DispatcherQueue;

        reader.ReplyDateFormatter = date => XamlHelpers.GetCreationDateString(
            DateTime.SpecifyKind(date, date.Kind == DateTimeKind.Utc ? DateTimeKind.Utc : DateTimeKind.Local), preferencesService.MailTimeFormatPreference);

        palette.Loaded += PaletteLoaded;
        palette.ActualThemeChanged += PaletteThemeChanged;
        Apply();
    }

    public void StartWatching()
    {
        _preferencesService.PreferenceChanged -= PreferenceChanged;
        _preferencesService.PreferenceChanged += PreferenceChanged;
        Apply();
    }

    public void StopWatching() => _preferencesService.PreferenceChanged -= PreferenceChanged;

    /// <summary>Reads the style and the theme's brushes again; the message changes only when the look did.</summary>
    public void Apply()
    {
        var style = _preferencesService.ConversationReplyStyle;
        var sheet = FluentFoldRowTemplate.CreateSheet(style, _palette.GetLightColors(), _palette.GetDarkColors());

        if (sheet == _sheet)
            return;

        _sheet = sheet;
        _reader.FoldRowTemplate = FluentFoldRowTemplate.Create(style, sheet);
        _reader.ReplyPictureSource = style != ConversationReplyStyle.PictureAndTwoLines ? null
            : static (name, address) => ReplyPictureLoader.Create(name, address, null);
        _reader.RefreshReplyRows();
    }

    private void PaletteLoaded(object sender, RoutedEventArgs e) => Apply();

    private void PaletteThemeChanged(FrameworkElement sender, object args) => Apply();

    private void PreferenceChanged(object? sender, string propertyName)
    {
        switch (propertyName)
        {
            case nameof(IPreferencesService.ConversationReplyStyle):
                _dispatcherQueue.TryEnqueue(Apply);
                break;
            case nameof(IPreferencesService.MailTimeFormatPreference):
                _dispatcherQueue.TryEnqueue(_reader.RefreshReplyRows);
                break;
        }
    }
}
