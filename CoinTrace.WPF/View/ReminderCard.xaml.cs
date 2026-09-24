using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Services;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Interaction logic for ReminderCard.xaml
    ///
    /// Shows <see cref="LoanSchedule.ReminderFor"/>'s message for a loan in a
    /// Friendly or Firm tone. The text can be edited before copying; switching
    /// the tone rewrites it.
    /// </summary>
    public partial class ReminderCard : UserControl
    {
        private Loan _loan;
        private bool _loading;

        public event EventHandler CloseRequested;

        public ReminderCard()
        {
            InitializeComponent();
        }

        /// <summary>Fills the card for <paramref name="loan"/>. Returns false when there's nothing to remind about (fully paid).</summary>
        public bool ShowFor(Loan loan)
        {
            _loan = loan;
            if (loan == null || LoanSchedule.ReminderFor(loan, DateTime.Today) == null)
                return false;

            var who = loan.Borrower?.Name ?? "(unknown borrower)";
            var contact = loan.Borrower?.Contact;
            TxtReminderSubtitle.Text = $"{loan.DisplayName} · {who}"
                + (string.IsNullOrWhiteSpace(contact) ? string.Empty : $" · {contact.Trim()}");

            _loading = true;
            // Late payments default to the firm version.
            bool late = loan.LateInstallmentCount > 0;
            RbFriendly.IsChecked = !late;
            RbFirm.IsChecked = late;
            _loading = false;

            FillMessage();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => BtnCopy.Focus()));
            return true;
        }

        private void FillMessage()
        {
            var tone = RbFirm.IsChecked == true ? LoanSchedule.ReminderTone.Firm : LoanSchedule.ReminderTone.Friendly;
            TxtMessage.Text = LoanSchedule.ReminderFor(_loan, DateTime.Today, tone) ?? string.Empty;
            TxtCopied.Visibility = Visibility.Collapsed;
        }

        private void Tone_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading || _loan == null) return;
            FillMessage();
        }

        private void BtnCopy_Click(object sender, RoutedEventArgs e)
        {
            // The clipboard can be briefly locked by another app - try a few times.
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Clipboard.SetText(TxtMessage.Text ?? string.Empty);
                    TxtCopied.Text = "Copied - paste it into SMS, Messenger or Viber.";
                    TxtCopied.Visibility = Visibility.Visible;
                    return;
                }
                catch (COMException)
                {
                    System.Threading.Thread.Sleep(60);
                }
            }
            TxtCopied.Text = "The clipboard is busy - select the text and press Ctrl+C instead.";
            TxtCopied.Visibility = Visibility.Visible;
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
