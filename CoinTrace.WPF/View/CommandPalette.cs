using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Services;
using MaterialDesignThemes.Wpf;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;

namespace CoinTrace.WPF.View
{
    /// <summary>One action the palette can run (title is a language key, resolved when the palette opens).</summary>
    public sealed record PaletteAction(string TitleKey, PackIconKind Icon, Action Run);

    /// <summary>
    /// Ctrl+K: one box that finds pages, actions ("New loan", "Back up now", ...) and borrowers by name, so the whole app can be
    /// driven from the keyboard. Opens as an in-app modal (<see cref="AppModal"/>); Up/Down move, Enter runs, Esc closes.
    /// With nothing typed it lists the pinned and recently opened pages, then the actions.
    /// </summary>
    public static class CommandPalette
    {
        private sealed record Entry(string Group, string Title, string Sub, PackIconKind Icon, Action Run, int Rank);

        public static void Show(Action<string> openPage, IReadOnlyList<PaletteAction> actions, Action<string> openBorrower)
        {
            if (AppModal.IsOpen) return;

            AppModal.Session session = null;
            List<Entry> shown = new();

            var box = new TextBox { Height = 44, FontSize = 15, Tag = Loc.Get("Str_Palette_Placeholder") };
            var list = new ListBox { MaxHeight = 380, BorderThickness = new Thickness(0), Margin = new Thickness(0, 10, 0, 0), Background = System.Windows.Media.Brushes.Transparent };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);

            var none = new TextBlock { Text = Loc.Get("Str_Palette_None"), Margin = new Thickness(4, 14, 0, 6), FontSize = 13, Visibility = Visibility.Collapsed };
            none.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            var hint = new TextBlock { Text = Loc.Get("Str_Palette_Hint"), Margin = new Thickness(4, 12, 0, 0), FontSize = 11 };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

            var stack = new StackPanel();
            stack.Children.Add(box);
            stack.Children.Add(list);
            stack.Children.Add(none);
            stack.Children.Add(hint);

            void Rebuild()
            {
                shown = Search(box.Text.Trim(), openPage, actions, openBorrower);
                list.Items.Clear();
                foreach (var entry in shown) list.Items.Add(Row(entry));
                list.SelectedIndex = shown.Count > 0 ? 0 : -1;
                none.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            void Run()
            {
                if (list.SelectedIndex < 0 || list.SelectedIndex >= shown.Count) return;
                var entry = shown[list.SelectedIndex];
                session?.Close();
                // after the modal is gone, so the page it opens gets the focus
                Application.Current.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, entry.Run);
            }

            void Move(int delta)
            {
                if (shown.Count == 0) return;
                int next = Math.Max(0, Math.Min(shown.Count - 1, list.SelectedIndex + delta));
                list.SelectedIndex = next;
                list.ScrollIntoView(list.SelectedItem);
            }

            box.TextChanged += (_, _) => Rebuild();
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Down) { Move(+1); e.Handled = true; }
                else if (e.Key == Key.Up) { Move(-1); e.Handled = true; }
                else if (e.Key == Key.PageDown) { Move(+6); e.Handled = true; }
                else if (e.Key == Key.PageUp) { Move(-6); e.Handled = true; }
            };
            list.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(list, source) is ListBoxItem item)
                {
                    list.SelectedItem = item;
                    Run();
                }
            };

            var card = AppModal.Card(stack, width: 760);
            card.VerticalAlignment = VerticalAlignment.Top;
            card.Margin = new Thickness(28, 90, 28, 28);

            session = AppModal.Open(card, onEscape: () => session?.Close(), onEnter: Run, focus: box);
            if (session == null) return;
            Rebuild();
        }

        // ------------------------------------------------------------------ what the palette finds

        private static List<Entry> Search(string query, Action<string> openPage, IReadOnlyList<PaletteAction> actions, Action<string> openBorrower)
        {
            var found = new List<Entry>();
            string pagesGroup = Loc.Get("Str_Palette_Pages");
            string actionsGroup = Loc.Get("Str_Palette_Actions");

            var pages = new List<(string Id, PackIconKind Icon, string Name, string Desc)>
            {
                (PageCatalog.HomeId, PackIconKind.HomeOutline, Loc.Get("Str_Main_Home"), Loc.Get("Str_Main_HomeTip")),
            };
            pages.AddRange(PageCatalog.All.Select(p => (p.Id, p.Icon, Loc.Get(p.NameKey), Loc.Get(p.DescKey))));
            pages.Add((PageCatalog.SettingsId, PackIconKind.Cog, Loc.Get("Str_Nav_Settings"), string.Empty));

            if (query.Length == 0)
            {
                // pinned first, then recent, then the actions
                var order = AppSettingsStore.FavoritePages.Concat(AppSettingsStore.RecentPages).Distinct().Take(8).ToList();
                foreach (var id in order)
                {
                    var page = pages.FirstOrDefault(p => p.Id == id);
                    if (page.Id == null) continue;
                    string captured = page.Id;
                    found.Add(new Entry(pagesGroup, page.Name, page.Desc, page.Icon, () => openPage(captured), 0));
                }
                foreach (var action in actions)
                    found.Add(new Entry(actionsGroup, Loc.Get(action.TitleKey), string.Empty, action.Icon, action.Run, 1));
                return found;
            }

            foreach (var page in pages)
            {
                int rank = Rank(query, page.Name, page.Desc);
                if (rank < 0) continue;
                string captured = page.Id;
                found.Add(new Entry(pagesGroup, page.Name, page.Desc, page.Icon, () => openPage(captured), rank));
            }
            foreach (var action in actions)
            {
                string title = Loc.Get(action.TitleKey);
                int rank = Rank(query, title, string.Empty);
                if (rank >= 0) found.Add(new Entry(actionsGroup, title, string.Empty, action.Icon, action.Run, rank));
            }

            try
            {
                DepositManager.Instance.EnsureLoaded();   // loads borrowers, loans and deposits
                string borrowersGroup = Loc.Get("Str_Palette_Borrowers");
                foreach (var borrower in BorrowerManager.Instance.Borrowers.Where(b => !string.IsNullOrWhiteSpace(b.Name)))
                {
                    int rank = Rank(query, borrower.Name, borrower.Contact ?? string.Empty);
                    if (rank < 0) continue;
                    string name = borrower.Name;
                    found.Add(new Entry(borrowersGroup, name, borrower.Contact ?? string.Empty, PackIconKind.AccountOutline, () => openBorrower(name), rank + 1));
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[CommandPalette] borrowers: {ex.Message}");
            }

            return found.OrderBy(e => e.Rank).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).Take(12).ToList();
        }

        /// <summary>0 = title starts with the query, 1 = title contains it, 2 = the detail text contains it, -1 = no match.</summary>
        private static int Rank(string query, string title, string detail)
        {
            if (title.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)) return 0;
            if (title.Contains(query, StringComparison.CurrentCultureIgnoreCase)) return 1;
            if (detail.Contains(query, StringComparison.CurrentCultureIgnoreCase)) return 2;
            return -1;
        }

        private static ListBoxItem Row(Entry entry)
        {
            var grid = new Grid { Margin = new Thickness(2, 3, 2, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var badge = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            badge.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
            badge.Child = new PackIcon { Kind = entry.Icon, Width = 18, Height = 18, Foreground = System.Windows.Media.Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            grid.Children.Add(badge);

            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = new TextBlock { Text = entry.Title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            texts.Children.Add(title);
            if (!string.IsNullOrEmpty(entry.Sub))
            {
                var sub = new TextBlock { Text = entry.Sub, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                texts.Children.Add(sub);
            }
            Grid.SetColumn(texts, 1);
            grid.Children.Add(texts);

            var group = new TextBlock { Text = entry.Group, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            group.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            Grid.SetColumn(group, 2);
            grid.Children.Add(group);

            return new ListBoxItem { Content = grid, Padding = new Thickness(8, 4, 8, 4) };
        }
    }
}
