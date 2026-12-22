using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View;

/// <summary>Create (existing is null) or edit one savings goal.</summary>
public partial class GoalDialogView : UserControl
{
    private readonly Goal? _existing;
    private readonly Action _close;

    public GoalDialogView(Goal? existing, Action close)
    {
        InitializeComponent();
        _existing = existing;
        _close = close;

        foreach (var (code, symbol) in Preferences.Currencies)
            CmbCurrency.Items.Add(new ComboBoxItem { Tag = code, Content = $"{code}  ({symbol})" });
        foreach (var p in Enum.GetValues<LoanPriority>())
            CmbPriority.Items.Add(new ComboBoxItem { Tag = p, Content = Loc.T($"Str_Loan_Priority_{p}") });

        TxtTitle.Text = Loc.T(existing == null ? "Str_Goal_NewTitle" : "Str_Goal_EditTitle");
        TxtName.Text = existing?.Name ?? "";
        TxtTarget.Text = existing == null ? "" : existing.Target.ToString("0.##", CultureInfo.CurrentCulture);
        TxtNotes.Text = existing?.Notes ?? "";
        CmbPriority.SelectedIndex = (int)(existing?.Priority ?? LoanPriority.Medium);
        DpDate.SelectedDate = existing?.TargetDate?.ToDateTime(TimeOnly.MinValue);
        string currency = existing?.Currency ?? Preferences.Currency;
        CmbCurrency.SelectedItem = CmbCurrency.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == currency);

        foreach (var (icon, color) in GoalIcons.All)
            LstIcons.Items.Add(new ListBoxItem
            {
                Tag = icon,
                Content = new PackIcon { Kind = CategoryPicker.Kind(icon), Width = 19, Height = 19, Foreground = (Brush)new BrushConverter().ConvertFromString(color)! },
            });
        LstIcons.SelectedItem = LstIcons.Items.Cast<ListBoxItem>().First(i => (string)i.Tag == GoalIcons.Of(existing?.Icon).Icon);

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => { Keyboard.Focus(TxtName); TxtName.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private string Currency => CmbCurrency.SelectedItem is ComboBoxItem { Tag: string c } ? c : "";

    private string AccountId => CmbAccount.SelectedItem is ComboBoxItem { Tag: string id } ? id : "";

    /// <summary>The accounts of the chosen currency that no other goal follows.</summary>
    private void Currency_Changed(object sender, SelectionChangedEventArgs e)
    {
        var taken = GoalStore.Instance.All.Where(g => g.Id != _existing?.Id).Select(g => g.AccountId).ToHashSet();
        CmbAccount.Items.Clear();
        foreach (var a in AccountStore.Instance.All
            .Where(a => a.Currency == Currency && !taken.Contains(a.Id))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            CmbAccount.Items.Add(new ComboBoxItem { Tag = a.Id, Content = a.Name });
        CmbAccount.SelectedItem = CmbAccount.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _existing?.AccountId);
        if (CmbAccount.SelectedItem == null && _existing == null && CmbAccount.Items.Count == 1) CmbAccount.SelectedIndex = 0;
        TxtAccountHint.Text = Loc.T(CmbAccount.Items.Count == 0 ? "Str_Goal_NoFreeAccount" : "Str_Goal_AccountHint");
        Field_Changed(sender, e);
    }

    private void Field_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtError != null) TxtError.Visibility = Visibility.Collapsed;
    }

    private void Date_Changed(object? sender, SelectionChangedEventArgs e) => Field_Changed(this, e);

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        var priority = CmbPriority.SelectedItem is ComboBoxItem { Tag: LoanPriority p } ? p : LoanPriority.Medium;
        DateOnly? date = DpDate.SelectedDate is { } d ? DateOnly.FromDateTime(d) : null;
        string? problem = decimal.TryParse(TxtTarget.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out decimal target)
            ? GoalStore.Instance.Save(_existing?.Id, TxtName.Text, target, Currency, AccountId, priority, date, TxtNotes.Text,
                (LstIcons.SelectedItem as ListBoxItem)?.Tag as string ?? GoalIcons.Plain)
            : "Str_Goal_TargetInvalid";
        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = Loc.T(problem);
        TxtError.Visibility = Visibility.Visible;
    }
}
