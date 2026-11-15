using System;
using System.Diagnostics;
using System.Linq;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Turns a loan's reminder text (<see cref="LoanSchedule.ReminderFor"/>) into something one click can send:
    /// a WhatsApp chat link or an email draft, picked from the borrower's free-form Contact field.
    /// Nothing is sent by the app: it only opens the link, and the person presses Send.
    /// </summary>
    public static class ReminderSender
    {
        /// <summary>The friendly reminder for what is due on the loan today, or null when nothing is due.</summary>
        public static string MessageFor(Loan loan)
            => loan == null ? null : LoanSchedule.ReminderFor(loan, DateTime.Today);

        /// <summary>Digits of the contact if it looks like a phone number (7+ digits and no @), else null. A leading + is dropped.</summary>
        public static string PhoneDigits(string contact)
        {
            if (string.IsNullOrWhiteSpace(contact) || contact.Contains('@')) return null;
            string digits = new string(contact.Where(char.IsDigit).ToArray());
            return digits.Length >= 7 ? digits : null;
        }

        /// <summary>The email address in the contact, or null.</summary>
        public static string EmailAddress(string contact)
        {
            if (string.IsNullOrWhiteSpace(contact)) return null;
            return contact.Split(new[] { ' ', ';', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(p => p.Contains('@') && p.IndexOf('@') > 0 && p.IndexOf('@') < p.Length - 1);
        }

        public static string WhatsAppUrl(string contact, string message)
        {
            string digits = PhoneDigits(contact);
            return digits == null ? null : $"https://wa.me/{digits}?text={Uri.EscapeDataString(message)}";
        }

        public static string MailtoUrl(string contact, string subject, string message)
        {
            string email = EmailAddress(contact);
            return email == null ? null : $"mailto:{email}?subject={Uri.EscapeDataString(subject)}&body={Uri.EscapeDataString(message)}";
        }

        public static void Open(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
    }
}