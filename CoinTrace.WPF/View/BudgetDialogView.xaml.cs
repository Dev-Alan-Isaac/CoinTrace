using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// Create (existing is null) or edit one budget. <c>save</c> gets category, amount, the month it is only for (null = every month) and notes, and returns
/// the key of the text that says what is wrong, or null when it worked; on null the card closes.
/// </summary>
public partial class BudgetDialogView : UserControl
{
    public delegate string? SaveBudget(string category, decimal amount, DateOnly? month, string notes);

    private static readonly string[] DefaultCategories =
        ["Str_Expense_Cat_Rent", "Str_Expense_Cat_Utilities", "Str_Expense_Cat_Food", "Str_Expense_Cat_Transport", "Str_Expense_Cat_Health", "Str_Expense_Cat_Education", "Str_Expense_Cat_Entertainment", "Str_Expense_Cat_Other"];

    private readonly SaveBudget _save;
    private readonly Action _close;

    /// <param name="month">The month the page is showing: offered as "only this month" (a budget for one month keeps its own month).</param>
    /// <param name="presetCategory">For the quick "Set budget" of a category that has expenses but no budget.</param>
    public BudgetDialogView(Budget? existing, DateOnly month, string presetCategory, decimal presetAmount, SaveBudget save, Action close)
    {
        InitializeComponent();
        _save = save;
        _close = close;

        var only = existing?.Month ?? month;
        CmbPeriod.Items.Add(new ComboBoxItem { Tag = null, Content = Loc.T("Str_Budget_EveryMonth") });
        CmbPeriod.Items.Add(new ComboBoxItem { Tag = only, Content = Loc.F("Str_Budget_OnlyMonth", only.ToString("MMMM yyyy", CultureInfo.CurrentUICulture)) });
        CmbPeriod.SelectedIndex = existing?.Month != null ? 1 : existing == null && presetCategory.Length > 0 ? 1 : 0;

        LblAmount.Text = Loc.F("Str_Budget_AmountField", Preferences.CurrencySymbol);
        TxtTitle.Text = Loc.T(existing == null ? "Str_Budget_NewTitle" : "Str_Budget_EditTitle");
        IdRow.Visibility = existing == null ? Visibility.Collapsed : Visibility.Visible;
        TxtId.Text = existing?.Id ?? "";
        TxtCategory.Text = existing?.Category ?? presetCategory;
        TxtAmount.Text = existing != null ? existing.Amount.ToString("0.##", CultureInfo.CurrentCulture)
            : presetAmount > 0 ? Math.Ceiling(presetAmount).ToString("0.##", CultureInfo.CurrentCulture) : "";
        TxtNotes.Text = existing?.Notes ?? "";

        var chips = ExpenseStore.Instance.Categories().Concat(DefaultCategories.Select(Loc.T))
            .Distinct(StringComparer.CurrentCultureIgnoreCase).Take(10).ToList();
        foreach (string name in chips)
        {
            var chip = new Button { Content = name, Height = 26, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 6), FontSize = 12, Focusable = false };
            chip.Click += (_, _) => { TxtCategory.Text = name; TxtCategory.CaretIndex = name.Length; TxtAmount.Focus(); };
            CategoryChips.Children.Add(chip);
        }

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            var box = presetCategory.Length > 0 ? TxtAmount : TxtCategory;
            Keyboard.Focus(box);
            box.SelectAll();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void Field_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtError != null) TxtError.Visibility = Visibility.Collapsed;
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        string? problem = null;
        if (!decimal.TryParse(TxtAmount.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out decimal amount)) problem = "Str_Budget_AmountInvalid";
        var period = CmbPeriod.SelectedItem is ComboBoxItem { Tag: DateOnly m } ? m : (DateOnly?)null;
        problem ??= _save(TxtCategory.Text, amount, period, TxtNotes.Text);
        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = Loc.F(problem, LoanStore.MaxAmount.ToString("N0", CultureInfo.CurrentUICulture), ExpenseStore.MaxCategoryLength, BudgetStore.MaxNotesLength);
        TxtError.Visibility = Visibility.Visible;
    }
}
