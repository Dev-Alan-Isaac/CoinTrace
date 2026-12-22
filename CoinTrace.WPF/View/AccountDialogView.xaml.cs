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
    public delegate string? SaveAccount(string name, AccountType type, string currency, decimal opening, string bank, string last4);

    private readonly SaveAccount _save;
    private readonly Action _close;

    public AccountDialogView(Account? existing, SaveAccount save, Action close)
    {
        InitializeComponent();
        _save = save;
        _close = close;

        foreach (var t in Enum.GetValues<AccountType>())
            CmbType.Items.Add(new ComboBoxItem { Tag = t, Content = TypeText(t) });
        foreach (var (code, symbol) in Preferences.Currencies)
            CmbCurrency.Items.Add(new ComboBoxItem { Tag = code, Content = $"{code}  ({symbol})" });

        TxtTitle.Text = Loc.T(existing == null ? "Str_Account_NewTitle" : "Str_Account_EditTitle");
        TxtName.Text = existing?.Name ?? "";
        CmbType.SelectedIndex = (int)(existing?.Type ?? AccountType.Bank);
        string currency = existing?.Currency ?? Preferences.Currency;
        CmbCurrency.SelectedItem = CmbCurrency.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == currency);
        TxtOpening.Text = (existing?.OpeningBalance ?? 0).ToString("0.##", CultureInfo.CurrentCulture);
        TxtBank.Text = existing?.Bank ?? "";
        TxtLast4.Text = existing?.Last4 ?? "";

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => { Keyboard.Focus(TxtName); TxtName.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    public static string TypeText(AccountType t) => Loc.T($"Str_Account_Type_{t}");

    private void Field_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtError != null) TxtError.Visibility = Visibility.Collapsed;
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        var type = CmbType.SelectedItem is ComboBoxItem { Tag: AccountType t } ? t : AccountType.Bank;
        string currency = CmbCurrency.SelectedItem is ComboBoxItem { Tag: string c } ? c : "";
        decimal opening = 0;
        string? problem = TxtOpening.Text.Trim().Length > 0 && !decimal.TryParse(TxtOpening.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out opening)
            ? "Str_Account_OpeningInvalid"
            : null;
        problem ??= _save(TxtName.Text, type, currency, opening, TxtBank.Text, TxtLast4.Text);
        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = Loc.T(problem);
        TxtError.Visibility = Visibility.Visible;
    }
}
