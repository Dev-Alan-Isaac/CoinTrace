using CoinTrace.WPF.Services;
using MaterialDesignThemes.Wpf;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using UserControl = System.Windows.Controls.UserControl;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Home: every page as a tile, grouped by section, with a search box. Built from
    /// <see cref="PageCatalog"/>, so a new page shows up here with no change to this file.
    /// Tile texts use resource references, so a language switch updates them at once;
    /// search matches the text of the language that is on screen.
    /// </summary>
    public partial class HomeView : UserControl
    {
        /// <summary>Raised with a <see cref="PageInfo.Id"/> when a tile is clicked.</summary>
        public event Action<string>? PageRequested;

        private sealed record Tile(PageInfo Page, Button Button);

        private readonly List<(string Section, Border Card, WrapPanel Wrap, List<Tile> Tiles)> _sections = new();

        public HomeView()
        {
            InitializeComponent();
            BuildSections();
            Loaded += (_, _) =>
            {
                RefreshHero();
                RefreshOverview();
                RefreshBackupNudge();
            };
        }

        /// <summary>Greeting by time of day and today's date (read when the page is shown, so a language switch applies).</summary>
        private void RefreshHero()
        {
            var now = DateTime.Now;
            string key = now.Hour < 12 ? "Str_Home_GreetMorning" : now.Hour < 19 ? "Str_Home_GreetAfternoon" : "Str_Home_GreetEvening";
            TxtGreeting.Text = Loc.Get(key);
            TxtToday.Text = now.ToString("D", System.Globalization.CultureInfo.CurrentCulture);
        }

        // "Not now" hides the nudge until the app is opened again.
        private static bool _nudgeSnoozed;

        private void RefreshBackupNudge()
        {
            var (needs, days) = BackupService.Instance.BackupStatus(DateTime.Today);
            if (!needs || _nudgeSnoozed)
            {
                BackupNudge.Visibility = Visibility.Collapsed;
                return;
            }

            TxtNudgeTitle.Text = days == null ? Loc.Get("Str_Home_NudgeNone") : Loc.Format("Str_Home_NudgeOld", days.Value);
            TxtNudgeSub.Text = AppSettingsStore.AutoBackup ? Loc.Get("Str_Home_NudgeSubAuto") : Loc.Get("Str_Home_NudgeSubOff");
            BackupNudge.Visibility = Visibility.Visible;
        }

        private void BtnNudgeBackup_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                BackupService.Instance.CreateBackup(BackupService.BackupKind.Manual);
                TxtNudgeTitle.Text = Loc.Get("Str_Home_NudgeDone");
                TxtNudgeSub.Text = string.Empty;
                BtnNudgeBackup.IsEnabled = false;
            }
            catch (Exception ex)
            {
                TxtNudgeTitle.Text = Loc.Format("Str_Settings_BackupFailed", ex.Message);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        private void BtnNudgeSettings_Click(object sender, RoutedEventArgs e) => PageRequested?.Invoke(PageCatalog.SettingsId);

        private void BtnNudgeLater_Click(object sender, RoutedEventArgs e)
        {
            _nudgeSnoozed = true;
            BackupNudge.Visibility = Visibility.Collapsed;
        }

        /// <summary>Fills the overview tiles (the numbers change while other pages are used, so on every visit).</summary>
        private void RefreshOverview()
        {
            var o = HomeOverview.Build();

            TxtOvOverdue.Text = o.OverdueAmount.ToMoney();
            TxtOvOverdue.SetResourceReference(TextBlock.ForegroundProperty, o.OverdueLoans > 0 ? "StatusErrorFg" : "TextPrimary");
            TxtOvOverdueSub.Text = Loc.Format("Str_Home_OvLoans", o.OverdueLoans);

            TxtOvDueSoon.Text = o.DueSoonAmount.ToMoney();
            TxtOvDueSoon.SetResourceReference(TextBlock.ForegroundProperty, o.DueSoonLoans > 0 ? "StatusWarningFg" : "TextPrimary");
            TxtOvDueSoonSub.Text = Loc.Format("Str_Home_OvLoans", o.DueSoonLoans);

            TxtOvOutstanding.Text = o.Outstanding.ToMoney();
            TxtOvOutstandingSub.Text = Loc.Format("Str_Home_OvActive", o.ActiveLoans);

            TxtOvSpent.Text = o.MonthExpenses.ToMoney();
            TxtOvSpentSub.Text = o.OverdueBills > 0 ? Loc.Format("Str_Home_OvBillsOverdue", o.OverdueBills) : Loc.Get("Str_Home_OvBillsOk");
        }

        private void OverviewTile_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: string id }) PageRequested?.Invoke(id);
        }

        /// <summary>Puts the cursor in the search box (Ctrl+K style entry).</summary>
        public void FocusSearch() => TxtSearch.Focus();

        private void BuildSections()
        {
            foreach (string section in PageCatalog.Sections)
            {
                var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
                var tiles = new List<Tile>();

                foreach (var page in PageCatalog.All.Where(p => p.Section == section))
                {
                    var button = BuildTile(page);
                    wrap.Children.Add(button);
                    tiles.Add(new Tile(page, button));
                }

                var header = new ContentControl
                {
                    Style = (Style)FindResource("CardHeader"),
                    Tag = PageCatalog.SectionIcon(section),
                    Margin = new Thickness(0, 0, 0, 12),
                };
                header.SetResourceReference(ContentControl.ContentProperty, PageCatalog.SectionTitleKey(section));

                var stack = new StackPanel();
                stack.Children.Add(header);
                stack.Children.Add(wrap);

                var card = new Border
                {
                    Style = (Style)FindResource("CardStyle"),
                    Margin = new Thickness(0, 0, 0, 12),
                    Padding = new Thickness(18, 16, 4, 4),
                    Child = stack,
                };
                SectionsPanel.Children.Add(card);
                _sections.Add((section, card, wrap, tiles));
            }
        }

        private Button BuildTile(PageInfo page)
        {
            var badge = new Border
            {
                Width = 38,
                Height = 38,
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(10),
                Child = new PackIcon
                {
                    Kind = page.Icon,
                    Width = 20,
                    Height = 20,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = System.Windows.Media.Brushes.White,
                },
            };
            badge.SetResourceReference(Border.BackgroundProperty, "AccentGradient");

            var name = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            name.SetResourceReference(TextBlock.TextProperty, page.NameKey);
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");

            var desc = new TextBlock { FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap, MaxHeight = 32 };
            desc.SetResourceReference(TextBlock.TextProperty, page.DescKey);
            desc.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(name);
            texts.Children.Add(desc);

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(texts, 1);
            row.Children.Add(badge);
            row.Children.Add(texts);

            var button = new Button
            {
                Style = (Style)FindResource("HomeTileStyle"),
                Width = 300,
                Height = 76,
                Content = row,
            };
            button.Click += (_, _) => PageRequested?.Invoke(page.Id);
            return button;
        }

        private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            string text = TxtSearch.Text.Trim();
            bool any = false;

            foreach (var (_, card, _, tiles) in _sections)
            {
                bool sectionHas = false;
                foreach (var tile in tiles)
                {
                    bool match = text.Length == 0
                        || Loc.Get(tile.Page.NameKey).Contains(text, StringComparison.CurrentCultureIgnoreCase)
                        || Loc.Get(tile.Page.DescKey).Contains(text, StringComparison.CurrentCultureIgnoreCase);
                    tile.Button.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                    sectionHas |= match;
                }
                card.Visibility = sectionHas ? Visibility.Visible : Visibility.Collapsed;
                any |= sectionHas;
            }

            TxtNoMatch.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
