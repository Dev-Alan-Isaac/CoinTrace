using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// Create (existing is null) or edit one account. <c>save</c> returns the key of the text that says what is wrong, or null when it worked;
/// on null the card closes.
/// </summary>
public partial class AccountDialogView : UserControl
{
    public delegate string? SaveAccount(string name, string type, string currency, decimal opening, string bank, string last4);

    private readonly SaveAccount _save;
    private readonly Action _close;

    public AccountDialogView(Account? existing, SaveAccount save, Action close)
    {
        InitializeComponent();
        _save = save;
        _close = close;

        foreach (var (code, symbol) in Preferences.Currencies)
            CmbCurrency.Items.Add(new ComboBoxItem { Tag = code, Content = $"{code}  ({symbol})" });

        TxtTitle.Text = Loc.T(existing == null ? "Str_Account_NewTitle" : "Str_Account_EditTitle");
        TxtName.Text = existing?.Name ?? "";
        var types = AccountTypeStore.Instance.Items();
        CategoryPicker.Fill(CmbType, types, existing?.Type ?? "Bank");
        if (CmbType.SelectedIndex < 0) CmbType.SelectedIndex = 0;   // "Bank" was deleted
        string currency = existing?.Currency ?? Preferences.Currency;
        CmbCurrency.SelectedItem = CmbCurrency.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == currency);
        TxtOpening.Text = (existing?.OpeningBalance ?? 0).ToString("0.##", CultureInfo.CurrentCulture);
        TxtBank.Text = existing?.Bank ?? "";
        TxtLast4.Text = existing?.Last4 ?? "";

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => { Keyboard.Focus(TxtName); TxtName.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private bool IsCash => CategoryPicker.Selected(CmbType) == "Cash";

    private void Type_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (BankRow == null) return;
        BankRow.Visibility = IsCash ? Visibility.Collapsed : Visibility.Visible;
        Field_Changed(sender, e);
    }

    private void Field_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtError != null) TxtError.Visibility = Visibility.Collapsed;
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        string type = CategoryPicker.Selected(CmbType);
        string currency = CmbCurrency.SelectedItem is ComboBoxItem { Tag: string c } ? c : "";
        decimal opening = 0;
        string? problem = TxtOpening.Text.Trim().Length > 0 && !decimal.TryParse(TxtOpening.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out opening)
            ? "Str_Account_OpeningInvalid"
            : null;
        problem ??= _save(TxtName.Text, type, currency, opening, IsCash ? "" : TxtBank.Text, IsCash ? "" : TxtLast4.Text);
        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = Loc.T(problem);
        TxtError.Visibility = Visibility.Visible;
    }
}
