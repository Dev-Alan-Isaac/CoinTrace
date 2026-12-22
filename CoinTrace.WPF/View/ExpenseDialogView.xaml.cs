using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// Create (existing is null) or edit one expense. <c>save</c> gets category, amount, due date, repeat, status and notes, and returns the key of the text
/// that says what is wrong, or null when it worked; on null the card closes.
/// </summary>
public partial class ExpenseDialogView : UserControl
{
    public delegate string? SaveExpense(string category, decimal amount, DateOnly due, ExpenseRepeat repeat, ExpenseStatus status, string notes, string accountId);

    /// <summary>The usual categories offered after the ones already used (keys of the texts).</summary>
    private static readonly string[] DefaultCategories =
        ["Str_Expense_Cat_Rent", "Str_Expense_Cat_Utilities", "Str_Expense_Cat_Food", "Str_Expense_Cat_Transport", "Str_Expense_Cat_Health", "Str_Expense_Cat_Education", "Str_Expense_Cat_Entertainment", "Str_Expense_Cat_Other"];

    private readonly SaveExpense _save;
    private readonly Action _close;

    public ExpenseDialogView(Expense? existing, SaveExpense save, Action close)
    {
        InitializeComponent();
        _save = save;
        _close = close;

        foreach (var r in Enum.GetValues<ExpenseRepeat>())
            CmbRepeat.Items.Add(new ComboBoxItem { Tag = r, Content = RepeatText(r) });
        foreach (var s in Enum.GetValues<ExpenseStatus>())
            CmbStatus.Items.Add(new ComboBoxItem { Tag = s, Content = Loc.T($"Str_Expense_Status_{s}") });

        LblAmount.Text = Loc.F("Str_Expense_AmountField", Preferences.CurrencySymbol);
        TxtTitle.Text = Loc.T(existing == null ? "Str_Expense_NewTitle" : "Str_Expense_EditTitle");
        IdRow.Visibility = existing == null ? Visibility.Collapsed : Visibility.Visible;
        TxtId.Text = existing?.Id ?? "";
        TxtCategory.Text = existing?.Category ?? "";
        TxtAmount.Text = existing == null ? "" : existing.Amount.ToString("0.##", CultureInfo.CurrentCulture);
        TxtNotes.Text = existing?.Notes ?? "";
        DpDue.SelectedDate = (existing?.DueDate ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);
        CmbRepeat.SelectedIndex = (int)(existing?.Repeat ?? ExpenseRepeat.None);
        CmbStatus.SelectedIndex = (int)(existing?.Status ?? ExpenseStatus.Pending);

        AccountPicker.Fill(CmbAccount, existing?.AccountId);

        var chips = ExpenseStore.Instance.Categories().Concat(DefaultCategories.Select(Loc.T))
            .Distinct(StringComparer.CurrentCultureIgnoreCase).Take(10).ToList();
        foreach (string name in chips)
        {
            var chip = new Button { Content = name, Height = 26, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 6), FontSize = 12, Focusable = false };
            chip.Click += (_, _) => { TxtCategory.Text = name; TxtCategory.CaretIndex = name.Length; TxtAmount.Focus(); };
            CategoryChips.Children.Add(chip);
        }

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => { Keyboard.Focus(TxtCategory); TxtCategory.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    public static string RepeatText(ExpenseRepeat r) => Loc.T($"Str_Expense_Repeat_{r}");

    private void Field_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtError != null) TxtError.Visibility = Visibility.Collapsed;
    }

    private void Date_Changed(object? sender, SelectionChangedEventArgs e) => Field_Changed(this, e);

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        string? problem = null;
        decimal amount = 0;
        DateOnly due = default;
        if (!decimal.TryParse(TxtAmount.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out amount)) problem = "Str_Expense_AmountInvalid";
        else if (DpDue.SelectedDate is not { } picked) problem = "Str_Expense_DateInvalid";
        else due = DateOnly.FromDateTime(picked);
        var repeat = CmbRepeat.SelectedItem is ComboBoxItem { Tag: ExpenseRepeat r } ? r : ExpenseRepeat.None;
        var status = CmbStatus.SelectedItem is ComboBoxItem { Tag: ExpenseStatus s } ? s : ExpenseStatus.Pending;
        problem ??= _save(TxtCategory.Text, amount, due, repeat, status, TxtNotes.Text, AccountPicker.Selected(CmbAccount));
        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = Loc.F(problem, LoanStore.MaxAmount.ToString("N0", CultureInfo.CurrentUICulture), ExpenseStore.MaxCategoryLength, ExpenseStore.MaxNotesLength);
        TxtError.Visibility = Visibility.Visible;
    }
}
