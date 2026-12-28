using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Misc;
using Wino.Mail.Controls.Core;
using Wino.Mail.Controls.Core.HoverActions;
using Wino.Mail.Controls.HoverActions;
using Wino.Mail.Controls.MailListView;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI.Views.Mail;
using WinRT;

namespace Wino.Mail.WinUI.Styles.Mail;

/// <summary>
/// Mail row body templates shared by the mail list and the Settings message list preview.
/// Connects the subject expander to its containing mail row.
/// </summary>
public sealed partial class MailListItemTemplates
{
    public MailListItemTemplates()
    {
        InitializeComponent();
    }

    // Personal build: x:Load creates this button only on rows with a code.
    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void CopyVerificationCode_Loaded(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        for (var parent = VisualTreeHelper.GetParent(button); parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is WinoMailListViewItem { HoverStrip: { } strip })
            {
                button.Tag = strip;
                // Copy only the displayed message, even when the row heads a conversation.
                strip.RegisterInlineAction(button, HoverActionKind.CopyCode,
                    new AsyncRelayCommand<HoverActionCommandRequest>(static request =>
                        CopyCodeAsync(request?.Row.SourceItem as MailItemViewModel)));
                return;
            }
        }
    }

    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void CopyVerificationCode_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: HoverActionsControl strip } button)
        {
            strip.UnregisterInlineAction(button);
            button.Tag = null;
        }
    }

    [DynamicWindowsRuntimeCast(typeof(Button))]
    private async void CopyVerificationCode_Click(object sender, RoutedEventArgs e)
        => await CopyCodeAsync(((Button)sender).DataContext as MailItemViewModel);

    private static async Task CopyCodeAsync(MailItemViewModel? item)
    {
        if (item is { IsDraft: false, ResolvedVerificationCode: { } code } &&
            WinoApplication.Current is App app)
            await app.CopyMailCodeAsync(item.UniqueId, code);
    }

    // Personal build: realized rows resolve a missing OTP locally; late body codes arrive via messenger.
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void VerificationCodeRootLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement root)
            return;

        if (root.DataContext is MailItemViewModel item && NeedsVerificationCodeLookup(item))
        {
            RegisterVerificationCodeRecipient(root);
            _ = ResolveLocalVerificationCodeAsync(root, item);
        }
        else
        {
            UnregisterVerificationCodeRecipient(root);
        }
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void VerificationCodeRootUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement root)
            UnregisterVerificationCodeRecipient(root);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void VerificationCodeRootDataContextChanged(FrameworkElement sender, DataContextChangedEventArgs e)
    {
        UnregisterVerificationCodeRecipient(sender);
        if (!sender.IsLoaded || e.NewValue is not MailItemViewModel item || !NeedsVerificationCodeLookup(item))
            return;

        RegisterVerificationCodeRecipient(sender);
        _ = ResolveLocalVerificationCodeAsync(sender, item);
    }

    private static bool NeedsVerificationCodeLookup(MailItemViewModel item)
        => !item.IsDraft && !item.HasVerificationCode &&
           VerificationCodeExtractor.HasStrongHint(item.Subject, item.MailCopy.PreviewText);

    private static void RegisterVerificationCodeRecipient(FrameworkElement root)
    {
        if (!WeakReferenceMessenger.Default.IsRegistered<VerificationCodeAvailable>(root))
        {
            WeakReferenceMessenger.Default.Register<VerificationCodeAvailable>(root, static (recipient, message) =>
                OnVerificationCodeAvailable(recipient, message));
        }
    }

    private static void UnregisterVerificationCodeRecipient(FrameworkElement root)
        => WeakReferenceMessenger.Default.Unregister<VerificationCodeAvailable>(root);

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private static void OnVerificationCodeAvailable(object recipient, VerificationCodeAvailable message)
    {
        if (recipient is not FrameworkElement root || root.DispatcherQueue is not { } dispatcher)
            return;

        dispatcher.TryEnqueue(() =>
        {
            if (!root.IsLoaded || root.DataContext is not MailItemViewModel item)
                return;

            var mail = item.MailCopy;
            var accountId = mail.AssignedAccount?.Id ?? mail.AssignedFolder?.MailAccountId;
            if (accountId != message.AccountId || mail.FileId != message.FileId || item.IsDraft)
                return;

            if (WinoApplication.Current is not App app)
                return;

            var resolver = app.Services.GetRequiredService<IVerificationCodeResolver>();
            if (resolver.GetCached(mail) is { } code)
                item.ApplyVerificationCode(code);
        });
    }

    private static async Task ResolveLocalVerificationCodeAsync(FrameworkElement root, MailItemViewModel item)
    {
        if (!root.IsLoaded || item.IsDraft || item.HasVerificationCode ||
            !VerificationCodeExtractor.HasStrongHint(item.Subject, item.MailCopy.PreviewText) ||
            root.DispatcherQueue is not { } dispatcher)
            return;

        if (WinoApplication.Current is not App app)
            return;

        var uniqueId = item.UniqueId;
        var fileId = item.MailCopy.FileId;
        var resolver = app.Services.GetRequiredService<IVerificationCodeResolver>();
        var code = await resolver.ResolveLocalAsync(item.MailCopy).ConfigureAwait(false);
        if (code is null)
            return;

        dispatcher.TryEnqueue(() =>
        {
            if (item.UniqueId != uniqueId || item.MailCopy.FileId != fileId)
                return;

            item.ApplyVerificationCode(code);
        });
    }

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private void ThreadSenderTextLoaded(object sender, RoutedEventArgs e)
    {
        Wino.Mail.WinUI.Helpers.MailRowSender.ApplyFrom((DependencyObject)sender);
        Wino.Mail.WinUI.Helpers.MailRowConversation.ApplyFrom((DependencyObject)sender);
    }

    [DynamicWindowsRuntimeCast(typeof(ContentPresenter))]
    private void ThreadChevronLoaded(object sender, RoutedEventArgs e)
    {
        var presenter = (ContentPresenter)sender;
        presenter.Content = null;
        presenter.Visibility = Visibility.Collapsed;

        // The shared body also appears in Settings, where there is no mail row.
        for (var parent = VisualTreeHelper.GetParent(presenter); parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is FrameworkElement { DataContext: MailListRow row })
            {
                if (row.Kind == MailListRowKind.ThreadHead)
                {
                    presenter.Content = row;
                    presenter.Visibility = Visibility.Visible;
                }

                return;
            }
        }
    }

    [DynamicWindowsRuntimeCast(typeof(ContentPresenter))]
    private void ThreadChevronUnloaded(object sender, RoutedEventArgs e)
    {
        var presenter = (ContentPresenter)sender;
        presenter.Content = null;
        presenter.Visibility = Visibility.Collapsed;
    }

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private void ThreadChevronPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        for (var parent = VisualTreeHelper.GetParent((DependencyObject)sender); parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is MailListPage page)
            {
                page.ThreadExpanderPointerPressed(sender, e);
                return;
            }
        }
    }
}
