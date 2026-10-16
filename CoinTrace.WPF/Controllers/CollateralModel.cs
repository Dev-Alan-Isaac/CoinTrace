using System;
using Newtonsoft.Json;

namespace CoinTrace.WPF.Models
{
    /// <summary>What happened to an item left as security.</summary>
    public enum CollateralStatus
    {
        Held,       // you still have it
        Returned,   // given back to the borrower (usually once the loan is paid)
        Kept        // kept because the loan wasn't paid
    }

    /// <summary>
    /// Something a borrower left as security for a loan - a phone, a motorcycle
    /// OR/CR, jewelry - with an optional photo. Linked by <see cref="LoanId"/>.
    /// The photo is copied into %AppData%\CoinTrace\Photos (so it's in backups);
    /// only its file name is saved. Saved to collateral.json by CollateralManager.
    /// </summary>
    public class Collateral : ObservableObject
    {
        private int _id;
        private int _loanId;
        private string _description = string.Empty;
        private decimal _estimatedValue;
        private DateTime _receivedDate = DateTime.Today;
        private CollateralStatus _status = CollateralStatus.Held;
        private DateTime? _returnedDate;
        private string _photoFile = string.Empty;
        private string _notes = string.Empty;
        private Loan _loan;
        private string _photoPath;

        public int Id
        {
            get => _id;
            set
            {
                if (Set(ref _id, value))
                    OnPropertyChanged(nameof(DisplayId));
            }
        }

        public int LoanId
        {
            get => _loanId;
            set => Set(ref _loanId, value);
        }

        /// <summary>What it is, e.g. "iPhone 13, blue, with box".</summary>
        public string Description
        {
            get => _description;
            set => Set(ref _description, value ?? string.Empty);
        }

        /// <summary>Roughly what it's worth (0 = not given).</summary>
        public decimal EstimatedValue
        {
            get => _estimatedValue;
            set => Set(ref _estimatedValue, Math.Max(0m, value));
        }

        public DateTime ReceivedDate
        {
            get => _receivedDate;
            set => Set(ref _receivedDate, value.Date);
        }

        public CollateralStatus Status
        {
            get => _status;
            set
            {
                if (Set(ref _status, value))
                    OnPropertyChanged(nameof(StatusLabel));
            }
        }

        /// <summary>When it was returned or kept.</summary>
        public DateTime? ReturnedDate
        {
            get => _returnedDate;
            set
            {
                if (Set(ref _returnedDate, value?.Date))
                    OnPropertyChanged(nameof(StatusLabel));
            }
        }

        /// <summary>File name inside the Photos folder ("" = no photo).</summary>
        public string PhotoFile
        {
            get => _photoFile;
            set
            {
                if (Set(ref _photoFile, value ?? string.Empty))
                    OnPropertyChanged(nameof(HasPhoto));
            }
        }

        public string Notes
        {
            get => _notes;
            set => Set(ref _notes, value ?? string.Empty);
        }

        [JsonIgnore]
        public Loan Loan
        {
            get => _loan;
            set => Set(ref _loan, value);
        }

        /// <summary>Full path of the photo, set by CollateralManager (null = none). Not saved.</summary>
        [JsonIgnore]
        public string PhotoPath
        {
            get => _photoPath;
            set => Set(ref _photoPath, value);
        }

        [JsonIgnore]
        public bool HasPhoto => !string.IsNullOrEmpty(PhotoFile);

        [JsonIgnore]
        public string DisplayId => $"C-{Id:D4}";

        [JsonIgnore]
        public string StatusLabel
        {
            get
            {
                string when = ReturnedDate.HasValue ? " " + CoinTrace.WPF.Services.Fmt.Date(ReturnedDate.Value) : string.Empty;
                switch (Status)
                {
                    case CollateralStatus.Returned: return CoinTrace.WPF.Services.Loc.Get("Str_Loan_Col_Returned") + when;
                    case CollateralStatus.Kept: return CoinTrace.WPF.Services.Loc.Get("Str_Loan_Col_Kept") + when;
                    default: return CoinTrace.WPF.Services.Loc.Get("Str_Loan_Col_Held");
                }
            }
        }

        public Collateral Clone() => (Collateral)MemberwiseClone();

        public void CopyDetailsFrom(Collateral other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            LoanId = other.LoanId;
            Loan = other.Loan;
            Description = other.Description;
            EstimatedValue = other.EstimatedValue;
            ReceivedDate = other.ReceivedDate;
            Status = other.Status;
            ReturnedDate = other.ReturnedDate;
            PhotoFile = other.PhotoFile;
            PhotoPath = other.PhotoPath;
            Notes = other.Notes;
        }
    }
}
