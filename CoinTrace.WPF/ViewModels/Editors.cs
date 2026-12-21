using CoinTrace.Core;
using CoinTrace.Core.Lending;
using CoinTrace.WPF.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CoinTrace.WPF.ViewModels;

/// <summary>A choice in a drop-down: an id and the text shown.</summary>
public sealed record Choice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

internal static class Errors
{
    public static string Text(LendingError e) => Loc.T("Str_Error_" + e);
}

// ==================================================================== borrower

public sealed partial class BorrowerEditorViewModel : DialogViewModel
{
    private readonly LendingService _lending;
    private readonly long _id;

    public BorrowerEditorViewModel(LendingService lending, Borrower? existing)
    {
        _lending = lending;
        _id = existing?.Id ?? 0;
        Title = Loc.T(existing == null ? "Str_Borrower_NewTitle" : "Str_Borrower_EditTitle");
        _name = existing?.Name ?? "";
        _phone = existing?.Phone ?? "";
        _address = existing?.Address ?? "";
        _notes = existing?.Notes ?? "";
    }

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _phone;
    [ObservableProperty] private string _address;
    [ObservableProperty] private string _notes;

    public long SavedId { get; private set; }

    [RelayCommand]
    private void Save()
    {
        var r = _lending.SaveBorrower(new Borrower { Id = _id, Name = Name, Phone = Phone, Address = Address, Notes = Notes });
        if (!r.Ok) { Error = Errors.Text(r.Error); return; }
        SavedId = r.Id;
        Close(true);
    }
}

// ==================================================================== loan

public sealed partial class LoanEditorViewModel : DialogViewModel
{
    private readonly LendingService _lending;
    private readonly long _id;

    public LoanEditorViewModel(LendingService lending, IClock clock, Loan? existing, long? borrowerId)
    {
        _lending = lending;
        _id = existing?.Id ?? 0;
        Title = Loc.T(existing == null ? "Str_Loan_NewTitle" : "Str_Loan_EditTitle");

        Borrowers = lending.Snapshot().Borrowers.Select(b => new Choice<long>(b.Borrower.Id, b.Borrower.Name)).ToList();
        Frequencies = Enum.GetValues<PaymentFrequency>().Select(f => new Choice<PaymentFrequency>(f, Loc.T("Str_Frequency_" + f))).ToList();

        var today = clock.Today;
        _borrower = Borrowers.FirstOrDefault(b => b.Value == (existing?.BorrowerId ?? borrowerId)) ?? (Borrowers.Count == 1 ? Borrowers[0] : null);
        _principal = existing == null ? "" : Fmt.Amount(existing.Principal);
        _interest = existing == null ? "0" : Fmt.Amount(existing.InterestPercent);
        _startDate = (existing?.StartDate ?? today).ToDateTime(TimeOnly.MinValue);
        _firstDueDate = (existing?.FirstDueDate ?? today.AddMonths(1)).ToDateTime(TimeOnly.MinValue);
        _frequency = Frequencies.First(f => f.Value == (existing?.Frequency ?? PaymentFrequency.Monthly));
        _installments = (existing?.Installments ?? 1).ToString();
        _notes = existing?.Notes ?? "";
        UpdatePreview();
    }

    public IReadOnlyList<Choice<long>> Borrowers { get; }
    public IReadOnlyList<Choice<PaymentFrequency>> Frequencies { get; }
    public bool HasNoBorrowers => Borrowers.Count == 0;

    [ObservableProperty] private Choice<long>? _borrower;
    [ObservableProperty] private string _principal;
    [ObservableProperty] private string _interest;
    [ObservableProperty] private DateTime? _startDate;
    [ObservableProperty] private DateTime? _firstDueDate;
    [ObservableProperty] private Choice<PaymentFrequency> _frequency;
    [ObservableProperty] private string _installments;
    [ObservableProperty] private string _notes;

    /// <summary>"Pays back $1,100.00 in 4 × $275.00, last on 1/5/2027", worked out as you type.</summary>
    [ObservableProperty] private string _preview = "";

    public bool IsInstalments => Frequency.Value != PaymentFrequency.Once;

    partial void OnPrincipalChanged(string value) => UpdatePreview();
    partial void OnInterestChanged(string value) => UpdatePreview();
    partial void OnInstallmentsChanged(string value) => UpdatePreview();
    partial void OnFirstDueDateChanged(DateTime? value) => UpdatePreview();
    partial void OnFrequencyChanged(Choice<PaymentFrequency> value)
    {
        OnPropertyChanged(nameof(IsInstalments));
        UpdatePreview();
    }

    private Loan? Build(out LendingError error)
    {
        error = LendingError.None;
        if (Borrower == null) { error = LendingError.BorrowerNotFound; return null; }
        if (!Fmt.TryParseAmount(Principal, out var principal)) { error = LendingError.AmountMustBePositive; return null; }
        if (!Fmt.TryParseAmount(Interest, out var interest)) { error = LendingError.InterestOutOfRange; return null; }
        int count = 1;
        if (IsInstalments && !int.TryParse(Installments, out count)) { error = LendingError.InstallmentsOutOfRange; return null; }
        var start = DateOnly.FromDateTime(StartDate ?? DateTime.Today);
        var first = DateOnly.FromDateTime(FirstDueDate ?? DateTime.Today);
        return new Loan
        {
            Id = _id,
            BorrowerId = Borrower.Value,
            Principal = principal,
            InterestPercent = interest,
            StartDate = start,
            FirstDueDate = first,
            Installments = count,
            Frequency = Frequency.Value,
            Notes = Notes,
        };
    }

    private void UpdatePreview()
    {
        var loan = Build(out _);
        if (loan == null || loan.Principal <= 0 || LendingRules.Check(LendingRules.Normalize(loan)) != LendingError.None)
        {
            Preview = "";
            return;
        }
        var s = LoanSchedule.Build(LendingRules.Normalize(loan));
        Preview = Loc.F("Str_Loan_Preview", Fmt.Money(s.Sum(i => i.Amount)), s.Count, Fmt.Money(s[0].Amount), Fmt.Date(s[^1].DueDate));
    }

    [RelayCommand]
    private void Save()
    {
        var loan = Build(out var error);
        if (loan == null) { Error = Errors.Text(error); return; }
        var r = _lending.SaveLoan(loan);
        if (!r.Ok) { Error = Errors.Text(r.Error); return; }
        Close(true);
    }
}

// ==================================================================== payment

public sealed partial class PaymentEditorViewModel : DialogViewModel
{
    private readonly LendingService _lending;
    private readonly Dictionary<long, LoanSummary> _open;

    public PaymentEditorViewModel(LendingService lending, IClock clock, long? loanId, decimal? amount)
    {
        _lending = lending;
        Title = Loc.T("Str_Payment_NewTitle");

        _open = lending.Snapshot().Loans.Where(l => l.Standing.Status != LoanStatus.Paid).ToDictionary(l => l.Loan.Id);
        Loans = _open.Values
            .OrderBy(l => l.BorrowerName, StringComparer.CurrentCultureIgnoreCase)
            .Select(l => new Choice<long>(l.Loan.Id, Loc.F("Str_Payment_LoanChoice", l.BorrowerName, l.Loan.Id, Fmt.Money(l.Standing.Balance))))
            .ToList();
        Methods = Enum.GetValues<PaymentMethod>().Select(m => new Choice<PaymentMethod>(m, Loc.T("Str_Method_" + m))).ToList();

        _date = clock.Today.ToDateTime(TimeOnly.MinValue);
        _method = Methods[0];
        _amount = amount is decimal a ? Fmt.Amount(a) : "";
        _loan = Loans.FirstOrDefault(l => l.Value == loanId) ?? (Loans.Count == 1 ? Loans[0] : null);
        if (_loan != null && amount == null) SuggestAmount(_loan.Value);
        UpdateInfo();
    }

    public IReadOnlyList<Choice<long>> Loans { get; }
    public IReadOnlyList<Choice<PaymentMethod>> Methods { get; }
    public bool HasNoLoans => Loans.Count == 0;

    [ObservableProperty] private Choice<long>? _loan;
    [ObservableProperty] private string _amount;
    [ObservableProperty] private DateTime? _date;
    [ObservableProperty] private Choice<PaymentMethod> _method;
    [ObservableProperty] private string _note = "";

    /// <summary>"Balance $550.00 · next instalment $275.00 on 1/7/2026"</summary>
    [ObservableProperty] private string _info = "";

    partial void OnLoanChanged(Choice<long>? value)
    {
        if (value != null) SuggestAmount(value.Value);
        UpdateInfo();
    }

    /// <summary>Fills in what is left of the next instalment.</summary>
    private void SuggestAmount(long loanId)
    {
        if (_open.TryGetValue(loanId, out var l) && l.Standing.Next is { } next)
            Amount = Fmt.Amount(next.Left);
    }

    private void UpdateInfo()
    {
        if (Loan == null || !_open.TryGetValue(Loan.Value, out var l)) { Info = ""; return; }
        Info = l.Standing.Next is { } n
            ? Loc.F("Str_Payment_Info", Fmt.Money(l.Standing.Balance), Fmt.Money(n.Left), Fmt.Date(n.DueDate))
            : "";
    }

    [RelayCommand]
    private void Save()
    {
        if (Loan == null) { Error = Errors.Text(LendingError.LoanNotFound); return; }
        if (!Fmt.TryParseAmount(Amount, out var amount)) { Error = Errors.Text(LendingError.AmountMustBePositive); return; }
        var r = _lending.RecordPayment(new Payment
        {
            LoanId = Loan.Value,
            Amount = amount,
            Date = DateOnly.FromDateTime(Date ?? DateTime.Today),
            Method = Method.Value,
            Note = Note,
        });
        if (!r.Ok) { Error = Errors.Text(r.Error); return; }
        Close(true);
    }
}

// ==================================================================== shared actions

/// <summary>The lending actions several pages offer (new loan from a borrower, record payment from Home...), with their questions.</summary>
public sealed class LendingActions
{
    private readonly LendingService _lending;
    private readonly DialogHost _dialogs;
    private readonly IClock _clock;

    public LendingActions(LendingService lending, DialogHost dialogs, IClock clock)
    {
        _lending = lending;
        _dialogs = dialogs;
        _clock = clock;
    }

    public Task<bool> EditBorrower(Borrower? b) => _dialogs.ShowAsync(new BorrowerEditorViewModel(_lending, b));

    public async Task DeleteBorrower(BorrowerSummary b)
    {
        if (b.LoanCount > 0)
        {
            await _dialogs.TellAsync(Loc.T("Str_Borrower_DeleteTitle"), Loc.F("Str_Borrower_DeleteBlocked", b.Borrower.Name, b.LoanCount));
            return;
        }
        if (!await _dialogs.ConfirmAsync(Loc.T("Str_Borrower_DeleteTitle"), Loc.F("Str_Borrower_DeleteAsk", b.Borrower.Name), Loc.T("Str_Common_Delete")))
            return;
        await Report(_lending.DeleteBorrower(b.Borrower.Id));
    }

    public Task<bool> EditLoan(Loan? loan, long? borrowerId = null)
        => _dialogs.ShowAsync(new LoanEditorViewModel(_lending, _clock, loan, borrowerId));

    public async Task DeleteLoan(LoanSummary l)
    {
        string message = l.Payments.Count == 0
            ? Loc.F("Str_Loan_DeleteAsk", l.Loan.Id, l.BorrowerName)
            : Loc.F("Str_Loan_DeleteAskPayments", l.Loan.Id, l.BorrowerName, l.Payments.Count, Fmt.Money(l.Standing.Paid));
        if (!await _dialogs.ConfirmAsync(Loc.T("Str_Loan_DeleteTitle"), message, Loc.T("Str_Common_Delete")))
            return;
        await Report(_lending.DeleteLoan(l.Loan.Id, withPayments: true));
    }

    public Task<bool> RecordPayment(long? loanId = null, decimal? amount = null)
        => _dialogs.ShowAsync(new PaymentEditorViewModel(_lending, _clock, loanId, amount));

    public async Task DeletePayment(Payment p, string borrowerName)
    {
        if (!await _dialogs.ConfirmAsync(Loc.T("Str_Payment_DeleteTitle"),
                Loc.F("Str_Payment_DeleteAsk", Fmt.Money(p.Amount), Fmt.Date(p.Date), borrowerName), Loc.T("Str_Common_Delete")))
            return;
        await Report(_lending.DeletePayment(p.Id));
    }

    private Task Report(LendingResult r)
        => r.Ok ? Task.CompletedTask : _dialogs.TellAsync(Loc.T("Str_Common_CouldNot"), Errors.Text(r.Error));
}
