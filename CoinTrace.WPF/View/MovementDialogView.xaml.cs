using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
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

    public MovementDialogView(AccountMovement? existing, string? presetAccountId, Action close, MovementKind presetKind = MovementKind.In)
    {
        InitializeComponent();
        _existing = existing;
        _close = close;

        foreach (var k in Enum.GetValues<MovementKind>())
            CmbKind.Items.Add(new ComboBoxItem { Tag = k, Content = Loc.T($"Str_Movement_Kind_{k}") });
        var balances = AccountLedger.CurrentBalances();   // null when they cannot be worked out: no amounts then
        var choices = _accounts.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new AccountChoice(a.Id, $"{a.Name}  ({a.Currency})",
                balances != null && balances.TryGetValue(a.Id, out var has) ? (has < 0 ? "-" : "") + Preferences.SymbolOf(a.Currency) + Math.Abs(has).ToString("N2", CultureInfo.CurrentUICulture) : ""))
            .ToList();
        var row = ChoiceTemplate();
        CmbAccount.ItemTemplate = CmbTo.ItemTemplate = row;
        CmbAccount.ItemsSource = CmbTo.ItemsSource = choices;

        TxtTitle.Text = Loc.T(existing == null ? "Str_Movement_NewTitle" : "Str_Movement_EditTitle");
        CmbKind.SelectedIndex = (int)(existing?.Kind ?? presetKind);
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

    private sealed record AccountChoice(string Id, string Name, string Balance);

    /// <summary>The name on the left and what the account has on the right, in one line and lined up from one account to the next.</summary>
    private static DataTemplate ChoiceTemplate()
    {
        static FrameworkElementFactory Cell(string path, double width, TextAlignment align)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding(path));
            text.SetValue(FrameworkElement.WidthProperty, width);
            text.SetValue(TextBlock.TextAlignmentProperty, align);
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            return text;
        }
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.AppendChild(Cell(nameof(AccountChoice.Name), 260, TextAlignment.Left));
        row.AppendChild(Cell(nameof(AccountChoice.Balance), 140, TextAlignment.Right));
        return new DataTemplate { VisualTree = row };
    }

    private static void Choose(ComboBox box, string? id)
        => box.SelectedItem = box.Items.Cast<AccountChoice>().FirstOrDefault(i => i.Id == id);

    private MovementKind Kind => CmbKind.SelectedItem is ComboBoxItem { Tag: MovementKind k } ? k : MovementKind.In;

    private Account? Picked(ComboBox box) => box.SelectedItem is AccountChoice { Id: var id } ? _accounts.FirstOrDefault(a => a.Id == id) : null;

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
        LblNote.Text = Loc.T(Kind == MovementKind.Out ? "Str_Movement_Why" : "Str_Deposit_Note");   // taking money out must say why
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
