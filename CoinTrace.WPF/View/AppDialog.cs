using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Services;
using MaterialDesignThemes.Wpf;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// The app's message box: a drop-in for <see cref="MessageBox.Show(string)"/> (same overloads, buttons, icons and results)
    /// that opens as an in-app modal over the main window (see <see cref="AppModal"/>) in the glass style, instead of a
    /// separate Windows window. Esc answers like closing the Windows box (Cancel, else No, else OK); Ctrl+C copies the text.
    /// When the in-app layer is not ready (start-up) or the window is closing, the Windows box is used, so a message is never lost.
    /// A call from another thread is moved to the UI thread.
    /// </summary>
    public static class AppDialog
    {
        public static MessageBoxResult Show(string text) => Show(null, text, "", MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);
        public static MessageBoxResult Show(string text, string caption) => Show(null, text, caption, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);
        public static MessageBoxResult Show(string text, string caption, MessageBoxButton button) => Show(null, text, caption, button, MessageBoxImage.None, MessageBoxResult.None);
        public static MessageBoxResult Show(string text, string caption, MessageBoxButton button, MessageBoxImage icon) => Show(null, text, caption, button, icon, MessageBoxResult.None);
        public static MessageBoxResult Show(string text, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult) => Show(null, text, caption, button, icon, defaultResult);
        public static MessageBoxResult Show(Window? owner, string text) => Show(owner, text, "", MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);
        public static MessageBoxResult Show(Window? owner, string text, string caption) => Show(owner, text, caption, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);
        public static MessageBoxResult Show(Window? owner, string text, string caption, MessageBoxButton button) => Show(owner, text, caption, button, MessageBoxImage.None, MessageBoxResult.None);
        public static MessageBoxResult Show(Window? owner, string text, string caption, MessageBoxButton button, MessageBoxImage icon) => Show(owner, text, caption, button, icon, MessageBoxResult.None);

        public static MessageBoxResult Show(Window? owner, string text, string caption, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult)
        {
            var app = Application.Current;
            if (app == null) return MessageBox.Show(text, caption, buttons, image, defaultResult);
            if (!app.Dispatcher.CheckAccess())
                return app.Dispatcher.Invoke(() => Show(owner, text, caption, buttons, image, defaultResult));

            try
            {
                var result = CloseResult(buttons);
                var list = ButtonsFor(buttons);
                var chosenDefault = defaultResult != MessageBoxResult.None && list.Contains(defaultResult) ? defaultResult : list[0];

                AppModal.Session? session = null;
                var card = AppModal.Card(Build(text ?? "", caption, list, chosenDefault, image, r => { result = r; session?.Close(); }), minWidth: 480, maxWidth: 820);
                Action escape = () => { result = CloseResult(buttons); session?.Close(); };
                session = AppModal.Open(card, onEscape: buttons == MessageBoxButton.YesNo ? null : escape);
                if (session == null) return Fallback(owner, text, caption, buttons, image, defaultResult);

                card.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
                    {
                        try { Clipboard.SetText(text ?? ""); }
                        catch (System.Runtime.InteropServices.ExternalException) { /* the clipboard was busy */ }
                        e.Handled = true;
                    }
                };

                session.Wait();
                return result;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.Xaml.XamlException)
            {
                return Fallback(owner, text, caption, buttons, image, defaultResult);
            }
        }

        /// <summary>
        /// "Saved to ..." after an export: an in-app modal with Open file, Show in folder and Close, instead of a Yes/No question.
        /// Falls back to the old "Open it now?" question when the in-app layer is not available.
        /// </summary>
        public static void ShowSaved(Window? owner, string title, string path)
        {
            var app = Application.Current;
            if (app == null) return;
            if (!app.Dispatcher.CheckAccess()) { app.Dispatcher.Invoke(() => ShowSaved(owner, title, path)); return; }

            Action? after = null;
            AppModal.Session? session = null;

            var root = new StackPanel();
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var badge = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top };
            badge.SetResourceReference(Border.BackgroundProperty, "StatusSuccessBg");
            var glyph = new PackIcon { Kind = PackIconKind.CheckCircleOutline, Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            glyph.SetResourceReference(Control.ForegroundProperty, "StatusSuccessFg");
            badge.Child = glyph;
            head.Children.Add(badge);

            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var heading = new TextBlock { Text = Loc.Get("Str_Saved_Title"), FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            var subtitle = new TextBlock { Text = title, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
            subtitle.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            var location = new TextBlock { Text = path, FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
            location.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            texts.Children.Add(heading);
            texts.Children.Add(subtitle);
            texts.Children.Add(location);
            Grid.SetColumn(texts, 1);
            head.Children.Add(texts);
            root.Children.Add(head);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
            Button Make(string key, bool primary, Action? run)
            {
                var b = new Button { Content = new TextBlock { Text = Loc.Get(key), VerticalAlignment = VerticalAlignment.Center }, MinWidth = 100, Height = 36, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(10, 0, 0, 0) };
                b.SetResourceReference(FrameworkElement.StyleProperty, primary ? "PrimaryButtonStyle" : "NeutralIconButtonStyle");
                b.Click += (_, _) => { after = run; session?.Close(); };
                return b;
            }
            row.Children.Add(Make("Str_Common_Close", false, null));
            row.Children.Add(Make("Str_Saved_Show", false, () => ShowInFolder(path)));
            row.Children.Add(Make("Str_Saved_Open", true, () => ExportHelper.OpenWithShell(path, owner)));
            root.Children.Add(row);

            var card = AppModal.Card(root, minWidth: 520, maxWidth: 820);
            session = AppModal.Open(card, onEscape: () => session?.Close());
            if (session == null)
            {
                if (Show(owner, Loc.Format("Str_Export_SavedTo0Open", path), title, MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                    ExportHelper.OpenWithShell(path, owner);
                return;
            }

            session.Wait();
            after?.Invoke();   // after the modal is gone, so the opened program can take the focus
        }

        private static void ShowInFolder(string path)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { /* nothing to select */ }
        }

        private static MessageBoxResult Fallback(Window? owner, string? text, string caption, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult) =>
            owner is { IsLoaded: true }
                ? MessageBox.Show(owner, text ?? "", caption, buttons, image, defaultResult)
                : MessageBox.Show(text ?? "", caption, buttons, image, defaultResult);

        // ------------------------------------------------------------------ look

        private static UIElement Build(string text, string caption, List<MessageBoxResult> list, MessageBoxResult chosenDefault, MessageBoxImage image, Action<MessageBoxResult> choose)
        {
            var root = new StackPanel();

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            if (IconFor(image) is { } icon)
            {
                var badge = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top };
                badge.SetResourceReference(Border.BackgroundProperty, icon.Bg);
                var glyph = new PackIcon { Kind = icon.Kind, Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                glyph.SetResourceReference(Control.ForegroundProperty, icon.Fg);
                badge.Child = glyph;
                body.Children.Add(badge);
            }

            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrWhiteSpace(caption))
            {
                var title = new TextBlock { Text = caption, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
                title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
                texts.Children.Add(title);
            }
            var message = new TextBlock { Text = text, FontSize = 13.5, TextWrapping = TextWrapping.Wrap };
            message.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            texts.Children.Add(new ScrollViewer
            {
                Content = message,
                MaxHeight = 360,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            });
            Grid.SetColumn(texts, 1);
            body.Children.Add(texts);
            root.Children.Add(body);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
            foreach (var result in list)
            {
                bool primary = result == chosenDefault;
                var button = new Button
                {
                    Content = new TextBlock { Text = Label(result), VerticalAlignment = VerticalAlignment.Center },
                    MinWidth = 92,
                    Height = 36,
                    Padding = new Thickness(16, 0, 16, 0),
                    Margin = new Thickness(10, 0, 0, 0),
                };
                button.SetResourceReference(FrameworkElement.StyleProperty, primary ? "PrimaryButtonStyle" : "NeutralIconButtonStyle");
                var captured = result;
                button.Click += (_, _) => choose(captured);
                row.Children.Add(button);
            }
            root.Children.Add(row);
            return root;
        }

        /// <summary>What Esc returns, like the Windows box: Cancel if there is one, else No, else OK.</summary>
        private static MessageBoxResult CloseResult(MessageBoxButton buttons) => buttons switch
        {
            MessageBoxButton.OKCancel or MessageBoxButton.YesNoCancel => MessageBoxResult.Cancel,
            MessageBoxButton.YesNo => MessageBoxResult.No,
            _ => MessageBoxResult.OK,
        };

        private static List<MessageBoxResult> ButtonsFor(MessageBoxButton buttons) => buttons switch
        {
            MessageBoxButton.OKCancel => new() { MessageBoxResult.OK, MessageBoxResult.Cancel },
            MessageBoxButton.YesNo => new() { MessageBoxResult.Yes, MessageBoxResult.No },
            MessageBoxButton.YesNoCancel => new() { MessageBoxResult.Yes, MessageBoxResult.No, MessageBoxResult.Cancel },
            _ => new() { MessageBoxResult.OK },
        };

        private static string Label(MessageBoxResult result) => result switch
        {
            MessageBoxResult.Yes => Loc.Get("Str_Msg_Yes"),
            MessageBoxResult.No => Loc.Get("Str_Msg_No"),
            MessageBoxResult.Cancel => Loc.Get("Str_Common_Cancel"),
            _ => Loc.Get("Str_Msg_Ok"),
        };

        private static (PackIconKind Kind, string Bg, string Fg)? IconFor(MessageBoxImage image) => image switch
        {
            MessageBoxImage.Error => (PackIconKind.CloseCircleOutline, "StatusErrorBg", "StatusErrorFg"),
            MessageBoxImage.Warning => (PackIconKind.AlertOutline, "StatusWarningBg", "StatusWarningFg"),
            MessageBoxImage.Question => (PackIconKind.HelpCircleOutline, "StatusInfoBg", "StatusInfoFg"),
            MessageBoxImage.Information => (PackIconKind.InformationOutline, "StatusInfoBg", "StatusInfoFg"),
            _ => null,
        };
    }
}
