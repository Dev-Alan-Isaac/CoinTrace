using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace CoinTrace.WPF.Models
{
    /// <summary>
    /// Where a borrower stands. Shown as a colored badge in the Borrowers grid
    /// (colors live in BorrowerView.xaml, not here, so the model stays UI-free).
    /// </summary>
    public enum BorrowerStatus
    {
        Active,
        Overdue,
        Settled,
        Inactive
    }

    /// <summary>
    /// One borrower record. Implements INotifyPropertyChanged so an edit
    /// made through BorrowerManager.Update shows up in the DataGrid
    /// immediately, without reloading the list.
    /// </summary>
    public class Borrower : INotifyPropertyChanged
    {
        private int _id;
        private string _name = string.Empty;
        private string _address = string.Empty;
        private string _contact = string.Empty;
        private BorrowerStatus _status = BorrowerStatus.Active;
        private string _notes = string.Empty;
        private DateTime _createdAt = DateTime.Now;

        public int Id
        {
            get => _id;
            set
            {
                if (Set(ref _id, value))
                    OnPropertyChanged(nameof(DisplayId));
            }
        }

        public string Name
        {
            get => _name;
            set => Set(ref _name, value ?? string.Empty);
        }

        public string Address
        {
            get => _address;
            set => Set(ref _address, value ?? string.Empty);
        }

        /// <summary>Phone number, email, or whatever the user types - kept free-form.</summary>
        public string Contact
        {
            get => _contact;
            set => Set(ref _contact, value ?? string.Empty);
        }

        public BorrowerStatus Status
        {
            get => _status;
            set => Set(ref _status, value);
        }

        public string Notes
        {
            get => _notes;
            set => Set(ref _notes, value ?? string.Empty);
        }

        public DateTime CreatedAt
        {
            get => _createdAt;
            set => Set(ref _createdAt, value);
        }

        /// <summary>Zero-padded ID for display, e.g. "B-0007". Not saved to disk.</summary>
        [JsonIgnore]
        public string DisplayId => $"B-{Id:D4}";

        /// <summary>Shallow copy - used by BorrowerManager to roll back a failed save.</summary>
        public Borrower Clone() => (Borrower)MemberwiseClone();

        /// <summary>Copies every editable field (not Id / CreatedAt) from another borrower.</summary>
        public void CopyDetailsFrom(Borrower other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            Name = other.Name;
            Address = other.Address;
            Contact = other.Contact;
            Status = other.Status;
            Notes = other.Notes;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        private bool Set<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }
    }
}
