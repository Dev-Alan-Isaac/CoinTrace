using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>Records money in, money out or a transfer between accounts, or edits one of those (existing).</summary>
public partial class MovementDialogView : UserControl
{
    private readonly AccountMovement? _existing;
    private readonly Action _close;
    private readonly IReadOnlyList<Account> _accounts = AccountStore.Instance.All;

    public MovementDialogView(AccountMovement? existing, string? presetAccountId, Action close)
    {
        InitializeComponent();
        _existing = existing;
        _close = close;

        foreach (var k in Enum.GetValues<MovementKind>())
            CmbKind.Items.Add(new ComboBoxItem { Tag = k, Content = Loc.T($"Str_Movement_Kind_{k}") });
        foreach (var a in _accounts.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            CmbAccount.Items.Add(new ComboBoxItem { Tag = a.Id, Content = $"{a.Name}  ({a.Currency})" });
            CmbTo.Items.Add(new ComboBoxItem { Tag = a.Id, Content = $"{a.Name}  ({a.Currency})" });
        }

        TxtTitle.Text = Loc.T(existing == null ? "Str_Movement_NewTitle" : "Str_Movement_EditTitle");
        CmbKind.SelectedIndex = (int)(existing?.Kind ?? MovementKind.In);
        Choose(CmbAccount, existing?.AccountId ?? presetAccountId ?? (_accounts.Count == 1 ? _accounts[0].Id : null));
        Choose(CmbTo, existing?.ToAccountId);
        DpDate.DisplayDateEnd = DateTime.Today;
        DpDate.SelectedDate = (existing?.Date ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);
        TxtAmount.Text = existing == null ? "" : existing.Amount.ToString("0.##", CultureInfo.CurrentCulture);
        TxtReceived.Text = existing is { Kind: MovementKind.Transfer } ? existing.ToAmount.ToString("0.##", CultureInfo.CurrentCulture) : "";
        TxtNote.Text = existing?.Note ?? "";
        Apply();

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => Keyboard.Focus(TxtAmount), System.Windows.Threading.DispatcherPriority.Input);
    }

    private static void Choose(ComboBox box, string? id)
        => box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == id);

    private MovementKind Kind => CmbKind.SelectedItem is ComboBoxItem { Tag: MovementKind k } ? k : MovementKind.In;

    private Account? Picked(ComboBox box) => box.SelectedItem is ComboBoxItem { Tag: string id } ? _accounts.FirstOrDefault(a => a.Id == id) : null;

    /// <summary>A transfer shows the destination, and the amount received when the two currencies differ.</summary>
    private void Apply()
    {
        bool transfer = Kind == MovementKind.Transfer;
        var from = Picked(CmbAccount);
        var to = transfer ? Picked(CmbTo) : null;
        bool exchange = from != null && to != null && from.Currency != to.Currency;
        ToPanel.Visibility = transfer ? Visibility.Visible : Visibility.Collapsed;
        ReceivedPanel.Visibility = exchange ? Visibility.Visible : Visibility.Collapsed;
        LblAccount.Text = Loc.T(transfer ? "Str_Movement_From" : "Str_Movement_Account");
        LblAmount.Text = Loc.F("Str_Expense_AmountField", from == null ? Preferences.CurrencySymbol : Preferences.SymbolOf(from.Currency));
        if (exchange) LblReceived.Text = Loc.F("Str_Movement_Received", Preferences.SymbolOf(to!.Currency));
    }

    private void Choice_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (TxtNote == null || LblReceived == null || DpDate == null) return;
        Apply();
        TxtError.Visibility = Visibility.Collapsed;
    }

    private void Field_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtError != null) TxtError.Visibility = Visibility.Collapsed;
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        static bool Number(TextBox box, out decimal v) => decimal.TryParse(box.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out v);

        string? problem = null;
        DateOnly date = default;
        decimal received = 0;
        if (!Number(TxtAmount, out decimal amount)) problem = "Str_Movement_AmountInvalid";
        else if (ReceivedPanel.Visibility == Visibility.Visible && !Number(TxtReceived, out received)) problem = "Str_Movement_ToAmountInvalid";
        else if (DpDate.SelectedDate is not { } picked) problem = "Str_Movement_DateInvalid";
        else date = DateOnly.FromDateTime(picked);
        problem ??= AccountStore.Instance.SaveMovement(_existing?.Id, Kind, Picked(CmbAccount)?.Id ?? "", Picked(CmbTo)?.Id ?? "", date, amount, received, TxtNote.Text);
        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = Loc.T(problem);
        TxtError.Visibility = Visibility.Visible;
    }
}
