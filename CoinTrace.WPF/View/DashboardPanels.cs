using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View;

/// <summary>Builds the three screens of the Reports page from the figures of <see cref="Dashboard"/>. It reads no store: everything is passed in.</summary>
internal static class DashboardPanels
{
    private const int ListLength = 6;

    private static CultureInfo Ci => CultureInfo.CurrentUICulture;
    private static string Money(decimal v) => (v < 0 ? "-" : "") + Preferences.CurrencySymbol + Math.Abs(v).ToString("N2", Ci);

    // ============================================================ personal

    /// <param name="categories">The expense categories, for their icons and colours.</param>
    public static FrameworkElement Personal(Dashboard.Personal p, DateOnly month, DateOnly today, IReadOnlyList<PickItem> categories)
    {
        var looks = categories.ToDictionary(c => c.Id, StringComparer.CurrentCultureIgnoreCase);
        (string Icon, string Color) Look(string category)
            => looks.TryGetValue(category, out var c) ? (c.Icon, c.Color) : ("TagOutline", PickColors.Or(null, category));

        var page = new StackPanel();
        page.Children.Add(Heading(Loc.F("Str_Dash_In", month.ToString("MMMM yyyy", Ci))));
        page.Children.Add(Cards(
            Stat(PackIconKind.CartOutline, "Str_Dash_Spent", Money(p.Spent), Loc.F("Str_Dash_BillsPaid", p.BillsPaid)),
            Stat(PackIconKind.PiggyBankOutline, "Str_Dash_Saved", (p.Saved > 0 ? "+" : "") + Money(p.Saved), Loc.T("Str_Dash_SavedHint")),
            Stat(PackIconKind.CashPlus, "Str_Dash_MoneyIn", Money(p.MoneyIn), Loc.T("Str_Dash_MoneyInHint")),
            Stat(PackIconKind.ScaleBalance, "Str_Dash_LeftOver", Money(p.LeftOver), Loc.T("Str_Dash_LeftOverHint"))));
        page.Children.Add(Heading(Loc.T("Str_Dash_Now")));
        page.Children.Add(Cards(
            Stat(PackIconKind.AlertCircleOutline, "Str_Dash_OverdueBills", Money(p.Overdue), p.OverdueCount == 0 ? Loc.T("Str_Dash_NothingOverdue") : Loc.F("Str_Dash_Bills", p.OverdueCount)),
            Stat(PackIconKind.CalendarClock, "Str_Dash_DueSoon", Money(p.DueSoon), Loc.F("Str_Dash_Bills", p.DueSoonCount)),
            Stat(PackIconKind.PiggyBank, "Str_Dash_TotalSaved", Money(p.TotalSaved),
                p.Targets > 0 ? Loc.F("Str_Dash_OfTargets", (p.TotalSaved * 100 / p.Targets).ToString("0.#", Ci), Money(p.Targets)) : Loc.T("Str_Dash_NoGoals")),
            Stat(PackIconKind.FlagOutline, "Str_Dash_GoalsReached", Loc.F("Str_Dash_Of", p.GoalsReached, p.Goals.Count), Loc.T("Str_Dash_GoalsReachedHint"))));

        decimal most = p.ByCategory.Count > 0 ? p.ByCategory.Max(s => s.Amount) : 0;
        var byCategory = p.ByCategory.Take(ListLength).Select(s =>
        {
            var look = s.Category != null ? Look(s.Category) : s.IsDebt ? ("CreditCardOutline", "#DC2626") : ("CashMinus", "#64748B");
            string name = s.Category ?? Loc.T(s.IsDebt ? "Str_Dash_DebtPayments" : "Str_Dash_TakenOut");
            return Item(look.Item1, look.Item2, name, null, Money(s.Amount), null, (double)(s.Amount * 100 / most));
        });
        page.Children.Add(Split(
            Chart("Str_Dash_SpentVsSaved", Loc.F("Str_Dash_SpentVsSavedHint", Money(p.SpentAndSaved.Sum(t => t.First)), Money(p.SpentAndSaved.Sum(t => t.Second))),
                p.SpentAndSaved, "Str_Dash_Spent", "Str_Dash_Saved"),
            List("Str_Dash_ByCategory", "Str_Dash_ByCategoryHint", "Str_Dash_NothingSpent", byCategory), 2.3));

        var bills = p.Bills.Take(ListLength).Select(b =>
        {
            var look = Look(b.Category);
            int days = b.Due.DayNumber - today.DayNumber;
            string when = days < 0 ? Loc.T("Str_Debt_State_Overdue") : days == 0 ? Loc.T("Str_Dash_DueToday") : Loc.F("Str_Dash_InDays", days);
            return Item(look.Icon, look.Color, b.Category, Loc.F("Str_Dash_DueOn", b.Due.ToString("d", Ci)), Money(b.Amount), when, null,
                days < 0 ? "StatusErrorFg" : days <= 3 ? "StatusWarningFg" : "TextSecondary");
        });
        var goals = p.Goals.Take(ListLength).Select(g =>
        {
            var look = GoalIcons.Of(g.Goal.Icon);
            string sub = g.Status.PerMonth is { } each && g.Goal.TargetDate is { } date
                ? Loc.F("Str_Dash_MonthsLeft", Math.Max(1, (date.Year - today.Year) * 12 + date.Month - today.Month), Money(each))
                : Loc.T($"Str_Goal_State_{g.Status.State}");
            return Item(look.Icon, look.Color, g.Goal.Name, sub, g.Status.Percent + "%", Loc.F("Str_Dash_Of", Money(g.Status.Saved), Money(g.Goal.Target)), (double)g.Status.Percent);
        });
        page.Children.Add(Split(
            List("Str_Dash_Upcoming", "Str_Dash_UpcomingHint", "Str_Dash_NoBills", bills),
            List("Str_Nav_Goals", "Str_Dash_GoalsHint", "Str_Dash_NoGoals", goals), 1));
        return page;
    }

    // ============================================================ lent

    public static FrameworkElement Lent(Dashboard.Lent l, DateOnly month)
    {
        var page = new StackPanel();
        decimal flow = l.Collected - l.LentOut;
        page.Children.Add(Heading(Loc.F("Str_Dash_In", month.ToString("MMMM yyyy", Ci))));
        page.Children.Add(Cards(
            Stat(PackIconKind.CashFast, "Str_Report_LentSeries", Money(l.LentOut), Loc.F("Str_Dash_NewLoans", l.NewLoans)),
            Stat(PackIconKind.CashPlus, "Str_Report_CollectedSeries", Money(l.Collected), Loc.F("Str_Dash_Deposits", l.Deposits)),
            Stat(PackIconKind.TrendingUp, "Str_Dash_Interest", Money(l.InterestEarned),
                Loc.F("Str_Dash_OfCollected", l.Collected > 0 ? Math.Round(l.InterestEarned * 100 / l.Collected).ToString("0", Ci) : "0")),
            Stat(PackIconKind.SwapVertical, "Str_Dash_CashFlow", Money(flow), Loc.T(flow < 0 ? "Str_Dash_MoreOut" : "Str_Dash_MoreIn"))));
        page.Children.Add(Heading(Loc.T("Str_Dash_Now")));
        page.Children.Add(Cards(
            Stat(PackIconKind.ScaleBalance, "Str_Dash_Outstanding", Money(l.Outstanding), Loc.F("Str_Dash_Across", l.ActiveLoans)),
            Stat(PackIconKind.AlertCircleOutline, "Str_Debt_State_Overdue", Money(l.Overdue), l.OverdueLoans == 0 ? Loc.T("Str_Dash_NoneLate") : Loc.F("Str_Dash_LateLoans", l.OverdueLoans)),
            Stat(PackIconKind.Percent, "Str_Dash_SoFar", (l.ToPaySoFar > 0 ? l.PaidSoFar * 100 / l.ToPaySoFar : 0).ToString("0.#", Ci) + "%",
                Loc.F("Str_Dash_Of", Money(l.PaidSoFar), Money(l.ToPaySoFar))),
            Stat(PackIconKind.AccountGroupOutline, "Str_Dash_Owing", l.BorrowersOwing.ToString(Ci), Loc.T("Str_Dash_OwingHint"))));

        int total = l.StatusOverdue + l.StatusUnpaid + l.StatusPartial + l.StatusPaid;
        var statuses = new[]
        {
            ("Str_Debt_State_Overdue", "#DC2626", l.StatusOverdue), ("Str_Dash_Unpaid", "#64748B", l.StatusUnpaid),
            ("Str_Dash_Partial", "#CA8A04", l.StatusPartial), ("Str_Debt_State_Paid", "#059669", l.StatusPaid),
        }.Select(s => Meter(Loc.T(s.Item1), s.Item2, Loc.F("Str_Dash_Loans", s.Item3), total == 0 ? 0 : s.Item3 * 100.0 / total));
        page.Children.Add(Split(
            Chart("Str_Report_LentVsCollected", Loc.F("Str_Dash_LentHint", Money(l.LentAndCollected.Sum(t => t.First)), Money(l.LentAndCollected.Sum(t => t.Second))),
                l.LentAndCollected, "Str_Report_LentSeries", "Str_Report_CollectedSeries"),
            List("Str_Report_ByStatus", "Str_Dash_StatusHint", "Str_Report_Nothing", total == 0 ? [] : statuses), 2.3));

        var top = l.TopBorrowers.Take(ListLength).Select(o =>
        {
            double share = (double)(o.Amount * 100 / l.Outstanding);
            return Item("AccountOutline", "#2563EB", o.Borrower?.Name ?? o.BorrowerId, o.BorrowerId + " · " + Loc.F("Str_Dash_Loans", o.Loans),
                Money(o.Amount), share.ToString("0", Ci) + "%", share);
        });
        var attention = l.Attention.Take(ListLength).Select(a => Item(a.Overdue ? "AlertCircleOutline" : "CalendarClock", a.Overdue ? "#DC2626" : "#CA8A04",
            a.Borrower, (a.Loan.Name.Length > 0 ? a.Loan.Name : a.Loan.Id) + " · " + a.Loan.End.ToString("d", Ci), Money(a.Owes),
            Loc.T(a.Overdue ? "Str_Debt_State_Overdue" : "Str_Dash_EndsSoon"), null, a.Overdue ? "StatusErrorFg" : "StatusWarningFg"));
        page.Children.Add(Split(
            List("Str_Dash_TopBorrowers", "Str_Dash_TopHint", "Str_Dash_NobodyOwes", top),
            List("Str_Dash_Attention", "Str_Dash_AttentionHint", "Str_Dash_AllCaughtUp", attention), 1));
        return page;
    }

    // ============================================================ net worth

    public static FrameworkElement NetWorth(IReadOnlyList<Dashboard.Worth> months, DateOnly asOf)
    {
        var now = months[^1];
        var left = new StackPanel();
        left.Children.Add(Card(Stack(
            Muted(Loc.T("Str_Dash_NetWorth")), Text(Money(now.Net), 30, FontWeights.SemiBold, "TextPrimary"),
            Muted(months.Count > 1 ? Loc.F("Str_Dash_Change", Signed(now.Net - months[^2].Net)) : Loc.T("Str_Dash_FirstMonth")),
            Muted(Loc.F("Str_Dash_AsOf", asOf.ToString("d", Ci))))));
        left.Children.Add(Card(Stack(
            Muted(Loc.T("Str_Dash_Own")), Line(Loc.T("Str_Nav_Accounts"), Money(now.Accounts)), Line(Loc.T("Str_Dash_LentOut"), Money(now.LentOut)),
            Rule(), Line(Loc.T("Str_Dash_TotalOwn"), Money(now.Own), "StatusSuccessFg"),
            Muted(Loc.F("Str_Dash_InGoals", Money(now.InGoals))))));
        left.Children.Add(Card(Stack(
            Muted(Loc.T("Str_Dash_Owe")), Line(Loc.T("Str_Nav_Debts"), Money(now.Debts)), Line(Loc.T("Str_Dash_Overdrawn"), Money(now.Overdrawn)),
            Rule(), Line(Loc.T("Str_Dash_TotalOwe"), Money(now.Owe), "StatusErrorFg"))));

        var right = new StackPanel();
        right.Children.Add(Chart("Str_Dash_OverTime", Loc.T("Str_Dash_OverTimeHint"),
            months.Select(w => new Dashboard.Trend(w.Month, w.Own, w.Owe)).ToList(), "Str_Dash_YouOwn", "Str_Dash_YouOwe"));

        var table = new Grid();
        for (int i = 0; i < 5; i++) table.ColumnDefinitions.Add(new ColumnDefinition());
        void Row(string[] cells, bool header)
        {
            int row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < cells.Length; i++)
            {
                var text = Text(cells[i], 12.5, header ? FontWeights.SemiBold : FontWeights.Normal, header ? "TextSecondary" : "TextPrimary");
                text.HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                text.Margin = new Thickness(6, 5, 6, 5);
                Grid.SetRow(text, row);
                Grid.SetColumn(text, i);
                table.Children.Add(text);
            }
        }
        Row([Loc.T("Str_Report_Month"), Loc.T("Str_Dash_YouOwn"), Loc.T("Str_Dash_YouOwe"), Loc.T("Str_Dash_NetWorth"), Loc.T("Str_Dash_ChangeColumn")], true);
        for (int i = months.Count - 1; i >= 0; i--)
            Row([months[i].Month.ToString("MMMM yyyy", Ci), Money(months[i].Own), Money(months[i].Owe), Money(months[i].Net), i == 0 ? "—" : Signed(months[i].Net - months[i - 1].Net)], false);
        right.Children.Add(Card(Stack(Title(Loc.T("Str_Dash_MonthByMonth")), table)));

        var page = new Grid();
        page.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        page.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(right, 1);
        right.Margin = new Thickness(12, 0, 0, 0);
        page.Children.Add(left);
        page.Children.Add(right);
        return page;
    }

    private static string Signed(decimal v) => (v > 0 ? "+" : "") + Money(v);

    // ============================================================ pieces

    private static TextBlock Text(string text, double size, FontWeight weight, string brush)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    private static TextBlock Muted(string text)
    {
        var block = Text(text, 11.5, FontWeights.Normal, "TextSecondary");
        block.TextWrapping = TextWrapping.Wrap;
        block.Margin = new Thickness(0, 3, 0, 0);
        return block;
    }

    private static TextBlock Title(string text) => Text(text, 14, FontWeights.SemiBold, "TextPrimary");

    private static FrameworkElement Heading(string text)
    {
        var block = Text(text.ToUpper(Ci), 11, FontWeights.Bold, "TextSecondary");
        block.Margin = new Thickness(2, 0, 0, 8);
        return block;
    }

    private static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    private static Border Card(UIElement content)
    {
        var card = new Border { Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 12), Child = content };
        card.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
        return card;
    }

    private static FrameworkElement Cards(params UIElement[] cards)
    {
        var grid = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, -12, 0) };
        foreach (var card in cards) grid.Children.Add(card);
        return grid;
    }

    private static Border Stat(PackIconKind icon, string labelKey, string value, string hint)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        var glyph = new PackIcon { Kind = icon, Width = 15, Height = 15, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(Control.ForegroundProperty, "TextSecondary");
        head.Children.Add(glyph);
        head.Children.Add(Text(Loc.T(labelKey), 12, FontWeights.SemiBold, "TextSecondary"));
        var number = Text(value, 22, FontWeights.SemiBold, "TextPrimary");
        number.Margin = new Thickness(0, 4, 0, 0);
        var card = Card(Stack(head, number, Muted(hint)));
        card.Margin = new Thickness(0, 0, 12, 12);
        return card;
    }

    /// <summary>Two cards side by side, the first <paramref name="share"/> times as wide as the second.</summary>
    private static FrameworkElement Split(Border first, Border second, double share)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(second, 2);
        grid.Children.Add(first);
        grid.Children.Add(second);
        return grid;
    }

    private static Border Chart(string titleKey, string hint, IReadOnlyList<Dashboard.Trend> trend, string firstKey, string secondKey)
    {
        var first = trend.Select(t => t.First).ToList();
        var second = trend.Select(t => t.Second).ToList();
        decimal max = ReportBuilder.RoundUp(Math.Max(first.Max(), second.Max()));
        var chart = new ReportChart(ChartKind.Columns, trend.Select(t => t.Month.ToString("MMM yy", Ci)).ToList(),
        [
            new(Loc.T(firstKey), ChartColor.First, first, first.Select(Money).ToList()),
            new(Loc.T(secondKey), ChartColor.Second, second, second.Select(Money).ToList()),
        ], max, Money(max), Money(max / 2), Money(0));
        var view = ReportChartView.Build(chart, forPrint: false);
        view.Margin = new Thickness(0, 14, 0, 0);
        return Card(Stack(Title(Loc.T(titleKey)), Muted(hint), view));
    }

    private static Border List(string titleKey, string hintKey, string emptyKey, IEnumerable<FrameworkElement> rows)
    {
        var panel = Stack(Title(Loc.T(titleKey)), Muted(Loc.T(hintKey)));
        var list = rows.ToList();
        if (list.Count == 0)
        {
            var empty = Muted(Loc.T(emptyKey));
            empty.FontSize = 13;
            empty.Margin = new Thickness(0, 14, 0, 0);
            panel.Children.Add(empty);
        }
        foreach (var row in list) panel.Children.Add(row);
        return Card(panel);
    }

    private static Brush Paint(string color) => (Brush)new BrushConverter().ConvertFromString(color)!;

    private static ProgressBar Bar(double percent, string color)
    {
        var bar = new ProgressBar { Value = percent, Foreground = Paint(color), Margin = new Thickness(0, 5, 0, 0) };
        bar.SetResourceReference(FrameworkElement.StyleProperty, "MeterBarStyle");
        bar.Foreground = Paint(color);
        return bar;
    }

    /// <summary>Icon on a tinted square, two lines of text, an amount on the right with a second line, and a bar when there is a share to show.</summary>
    private static FrameworkElement Item(string icon, string color, string title, string? subtitle, string value, string? note, double? percent, string noteBrush = "TextSecondary")
    {
        var badge = new Grid { Width = 34, Height = 34, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        badge.Children.Add(new Border { Background = Paint(color), CornerRadius = new CornerRadius(9), Opacity = 0.18 });
        badge.Children.Add(new PackIcon
        {
            Kind = CategoryPicker.Kind(icon), Width = 18, Height = 18, Foreground = Paint(color),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });

        var amount = Text(value, 13, FontWeights.SemiBold, "TextPrimary");
        amount.HorizontalAlignment = HorizontalAlignment.Right;
        var side = Stack(amount);
        if (note != null)
        {
            var small = Text(note, 11.5, FontWeights.Normal, noteBrush);
            small.HorizontalAlignment = HorizontalAlignment.Right;
            side.Children.Add(small);
        }
        var names = Stack(Text(title, 13, FontWeights.SemiBold, "TextPrimary"));
        if (subtitle != null) names.Children.Add(Text(subtitle, 11.5, FontWeights.Normal, "TextSecondary"));
        var text = new DockPanel();
        DockPanel.SetDock(side, Dock.Right);
        side.Margin = new Thickness(8, 0, 0, 0);
        text.Children.Add(side);
        text.Children.Add(names);

        var body = Stack(text);
        if (percent is { } share) body.Children.Add(Bar(share, color));
        var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        row.Children.Add(badge);
        row.Children.Add(body);
        return row;
    }

    private static FrameworkElement Meter(string name, string color, string value, double percent)
    {
        var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = Paint(color), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        var right = Text(value, 12.5, FontWeights.SemiBold, "TextPrimary");
        DockPanel.SetDock(right, Dock.Right);
        var line = new DockPanel();
        line.Children.Add(right);
        line.Children.Add(dot);
        line.Children.Add(Text(name, 12.5, FontWeights.Normal, "TextPrimary"));
        var panel = Stack(line, Bar(percent, color));
        panel.Margin = new Thickness(0, 14, 0, 0);
        return panel;
    }

    private static FrameworkElement Line(string name, string value, string brush = "TextPrimary")
    {
        var right = Text(value, 13, FontWeights.SemiBold, brush);
        DockPanel.SetDock(right, Dock.Right);
        var line = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        line.Children.Add(right);
        line.Children.Add(Text(name, 13, FontWeights.Normal, "TextPrimary"));
        return line;
    }

    private static FrameworkElement Rule()
    {
        var rule = new Border { Height = 1, Margin = new Thickness(0, 10, 0, 2) };
        rule.SetResourceReference(Border.BackgroundProperty, "CardBorder");
        return rule;
    }
}
