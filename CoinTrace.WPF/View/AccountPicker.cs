using System.Windows.Controls;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>The optional account of a loan, deposit or expense, in their cards.</summary>
internal static class AccountPicker
{
    /// <summary>"No account", then the accounts in the app's currency. The one the record already has stays listed even if the currency changed since.</summary>
    public static void Fill(ComboBox box, string? current)
    {
        box.Items.Clear();
        box.Items.Add(new ComboBoxItem { Tag = "", Content = Loc.T("Str_Account_None") });
        foreach (var a in AccountStore.Instance.All
            .Where(a => a.Currency == Preferences.Currency || a.Id == current)
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            box.Items.Add(new ComboBoxItem { Tag = a.Id, Content = a.Name });

        // an account that no longer exists (or cannot be read) is kept as it is, not silently dropped
        if (!string.IsNullOrEmpty(current) && box.Items.Cast<ComboBoxItem>().All(i => (string)i.Tag != current))
            box.Items.Add(new ComboBoxItem { Tag = current, Content = current });
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == (current ?? ""));
    }

    public static string Selected(ComboBox box) => box.SelectedItem is ComboBoxItem { Tag: string id } ? id : "";
}
