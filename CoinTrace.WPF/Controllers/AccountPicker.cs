using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using CoinTrace.WPF.Services;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// The optional "Account" dropdown used by every money dialog (income, deposits,
    /// loans, paying a bill, savings, debt payments, transfers). First item is
    /// "No account" (the record then doesn't move any balance). Closed accounts are
    /// left out, except the one already chosen on the record being edited.
    /// Uses the "AccountChoiceItem" template from DialogStyles.xaml.
    /// </summary>
    public static class AccountPicker
    {
        public sealed class Choice
        {
            public int? Id { get; set; }
            public string Label { get; set; } = string.Empty;
            public string BalanceText { get; set; } = string.Empty;
            public override string ToString() => string.IsNullOrEmpty(BalanceText) ? Label : $"{Label}   ·   {BalanceText}";
        }

        /// <summary>Fills <paramref name="combo"/> and selects <paramref name="selectedId"/> (or "No account").</summary>
        public static void Fill(ComboBox combo, int? selectedId, string noneLabel = null)
        {
            var manager = AccountManager.Instance;
            try { manager.EnsureLoaded(); } catch { /* shown on the Accounts page */ }

            var choices = new List<Choice> { new Choice { Id = null, Label = noneLabel ?? Loc.Get("Str_Picker_NoAccount") } };
            choices.AddRange(manager.Accounts
                .Where(a => !a.IsArchived || a.Id == selectedId)
                .OrderBy(a => a.IsArchived).ThenBy(a => a.Type).ThenBy(a => a.Name)
                .Select(a => new Choice
                {
                    Id = a.Id,
                    Label = a.IsArchived ? a.Name + " (" + Loc.Get("Str_Picker_Closed") + ")" : a.Name,
                    BalanceText = Fmt.Money(a.Balance)
                }));

            combo.ItemsSource = choices;
            combo.SelectedItem = choices.FirstOrDefault(c => c.Id == selectedId) ?? choices[0];
        }

        /// <summary>The chosen account's ID, or null for "No account".</summary>
        public static int? SelectedId(ComboBox combo) => (combo.SelectedItem as Choice)?.Id;

        /// <summary>True when there are accounts to pick from (the field can be hidden otherwise).</summary>
        public static bool AnyAccounts
        {
            get
            {
                try { AccountManager.Instance.EnsureLoaded(); } catch { return false; }
                return AccountManager.Instance.Accounts.Any(a => !a.IsArchived);
            }
        }
    }
}
