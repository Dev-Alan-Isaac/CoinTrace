using System;
using System.Collections.Generic;
using Newtonsoft.Json;   // [JsonIgnore] / [JsonProperty] - data files are read/written with Newtonsoft

namespace CoinTrace.WPF.Models
{
    // =====================================================================
    //  Borrower
    // =====================================================================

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

    /// <summary>One borrower record. Saved to borrowers.json by BorrowerManager.</summary>
    public class Borrower : ObservableObject
    {
        private int _id;
        private string _name = string.Empty;
        private string _address = string.Empty;
        private string _contact = string.Empty;
        private BorrowerStatus _status = BorrowerStatus.Active;
        private string _notes = string.Empty;
        private DateTime _createdAt = DateTime.Now;
        private int _loanCount;
        private decimal _balance;
        private string _legacyId;
        private BorrowerReliability _reliability = BorrowerReliability.None;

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

        /// <summary>
        /// The ID this borrower had in an older borrowers.json that used text/GUID
        /// IDs (e.g. "3f2b8c1e-..."). Kept so old loans that point at a borrower by
        /// that GUID still find the right person. Null for borrowers created in
        /// this version, and then left out of the file entirely.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string LegacyId
        {
            get => _legacyId;
            set => _legacyId = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        /// <summary>Zero-padded ID for display, e.g. "B-0007". Not saved to disk.</summary>
        [JsonIgnore]
        public string DisplayId => $"B-{Id:D4}";

        /// <summary>How many loans this borrower has. Kept up to date by LoanManager; not saved.</summary>
        [JsonIgnore]
        public int LoanCount
        {
            get => _loanCount;
            set => Set(ref _loanCount, value);
        }

        /// <summary>Total still owed across all of this borrower's loans. Kept up to date by LoanManager; not saved.</summary>
        [JsonIgnore]
        public decimal Balance
        {
            get => _balance;
            set => Set(ref _balance, value);
        }

        /// <summary>How reliably this borrower pays, from their payment history. Kept up to date by DepositManager; not saved.</summary>
        [JsonIgnore]
        public BorrowerReliability Reliability
        {
            get => _reliability;
            set => Set(ref _reliability, value ?? BorrowerReliability.None);
        }

        /// <summary>Shallow copy - used by BorrowerManager to roll back a failed save.</summary>
        public Borrower Clone() => (Borrower)MemberwiseClone();

        /// <summary>Copies every editable field (not Id / CreatedAt / loan totals) from another borrower.</summary>
        public void CopyDetailsFrom(Borrower other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            Name = other.Name;
            Address = other.Address;
            Contact = other.Contact;
            Status = other.Status;
            Notes = other.Notes;
        }
    }

    // =====================================================================
    //  Find / summary (plain data - the matching lives in BorrowerManager)
    // =====================================================================

    /// <summary>Which field(s) the Find search text is looked for in.</summary>
    public enum BorrowerSearchField
    {
        Everything,
        Name,
        Id,
        Address,
        Contact,
        Notes
    }

    /// <summary>Filter on what a borrower owes / whether they have loans.</summary>
    public enum BorrowerBalanceFilter
    {
        Any,
        OwesMoney,
        OwesNothing,
        HasLoans,
        NoLoans
    }

    /// <summary>The Find card / sidebar choices. A null Status means "all statuses".</summary>
    public sealed record BorrowerFilter(
        string Text = "",
        BorrowerSearchField Field = BorrowerSearchField.Everything,
        BorrowerStatus? Status = null,
        BorrowerBalanceFilter Balance = BorrowerBalanceFilter.Any)
    {
        public static BorrowerFilter None { get; } = new BorrowerFilter();

        /// <summary>True when anything narrows the list.</summary>
        public bool IsActive => !string.IsNullOrWhiteSpace(Text) || Status != null || Balance != BorrowerBalanceFilter.Any;
    }

    /// <summary>Counts shown in the list header and the sidebar summary.</summary>
    public sealed record BorrowerSummary(int Total, int Shown, int Active, int Overdue, int Settled, int Inactive, decimal TotalOwed);

    /// <summary>Why a borrower name was rejected (the view turns this into a translated message).</summary>
    public enum BorrowerNameError
    {
        None,
        Required,
        TooLong
    }
}
