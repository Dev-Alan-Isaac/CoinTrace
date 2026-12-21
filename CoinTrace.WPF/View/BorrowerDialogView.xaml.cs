using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// Create (existing is null) or edit one borrower. <c>save</c> gets name, status and notes and returns the key of the text that says what
/// is wrong, or null when it worked; on null the card closes.
/// </summary>
public partial class BorrowerDialogView : UserControl
{
    private readonly Func<string, BorrowerStatus, string, string?> _save;
    private readonly Action _close;

    public BorrowerDialogView(Borrower? existing, Func<string, BorrowerStatus, string, string?> save, Action close)
    {
        InitializeComponent();
        _save = save;
        _close = close;

        foreach (var status in Enum.GetValues<BorrowerStatus>())
            CmbStatus.Items.Add(new ComboBoxItem { Tag = status, Content = StatusText(status) });

        TxtTitle.Text = Loc.T(existing == null ? "Str_Borrower_NewTitle" : "Str_Borrower_EditTitle");
        IdRow.Visibility = existing == null ? Visibility.Collapsed : Visibility.Visible;
        TxtId.Text = existing?.Id ?? "";
        TxtName.Text = existing?.Name ?? "";
        TxtNotes.Text = existing?.Notes ?? "";
        CmbStatus.SelectedIndex = (int)(existing?.Status ?? BorrowerStatus.Active);

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => { Keyboard.Focus(TxtName); TxtName.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    public static string StatusText(BorrowerStatus status) => Loc.T($"Str_Borrower_Status_{status}");

    private void Field_Changed(object sender, TextChangedEventArgs e)
    {
        if (TxtError != null) TxtError.Visibility = Visibility.Collapsed;
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        var status = CmbStatus.SelectedItem is ComboBoxItem { Tag: BorrowerStatus s } ? s : BorrowerStatus.Active;
        string? problem = _save(TxtName.Text, status, TxtNotes.Text);
        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = Loc.F(problem, BorrowerStore.MaxNameLength, BorrowerStore.MaxNotesLength);
        TxtError.Visibility = Visibility.Visible;
    }
}
