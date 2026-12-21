using System.Diagnostics;
using System.IO;
using CoinTrace.Core;
using CoinTrace.Core.Data;
using CoinTrace.Core.Lending;
using CoinTrace.WPF.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CoinTrace.WPF.ViewModels;

internal static class Text
{
    public static bool Has(string? haystack, string needle)
        => !string.IsNullOrEmpty(haystack) && haystack.Contains(needle, StringComparison.CurrentCultureIgnoreCase);
}

// ==================================================================== home

public sealed partial class HomeViewModel : PageViewModel
{
    private readonly LendingService _lending;
    private readonly LendingActions _actions;

    public HomeViewModel(LendingService lending, LendingActions actions)
    {
        _lending = lending;
        _actions = actions;
    }

    /// <summary>Set by the shell: opens a page by its navigation key.</summary>
    public Action<string>? OpenPage { get; set; }

    [ObservableProperty] private LendingTotals? _totals;
    [ObservableProperty] private IReadOnlyList<DueItem> _due = Array.Empty<DueItem>();
    [ObservableProperty] private bool _hasNothingYet;

    public override void Load()
    {
        var snap = _lending.Snapshot();
        Totals = snap.Totals;
        Due = snap.DueWithin(14);
        HasNothingYet = snap.Borrowers.Count == 0;
    }

    [RelayCommand]
    private Task RecordPayment(DueItem item) => _actions.RecordPayment(item.Loan.Loan.Id, item.Installment.Left);

    [RelayCommand]
    private void Open(string key) => OpenPage?.Invoke(key);

    [RelayCommand]
    private async Task NewBorrower()
    {
        if (await _actions.EditBorrower(null)) OpenPage?.Invoke("Borrowers");
    }
}

// ==================================================================== borrowers

public sealed partial class BorrowersViewModel : PageViewModel
{
    private readonly LendingService _lending;
    private readonly LendingActions _actions;
    private LendingSnapshot? _snap;

    public BorrowersViewModel(LendingService lending, LendingActions actions)
    {
        _lending = lending;
        _actions = actions;
    }

    [ObservableProperty] private string _search = "";
    /// <summary>"All" or a <see cref="BorrowerStatus"/> name.</summary>
    [ObservableProperty] private string _statusFilter = "All";
    [ObservableProperty] private IReadOnlyList<BorrowerSummary> _rows = Array.Empty<BorrowerSummary>();
    [ObservableProperty] private BorrowerSummary? _selected;
    [ObservableProperty] private IReadOnlyList<LoanSummary> _selectedLoans = Array.Empty<LoanSummary>();
    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private decimal _shownOwed;
    [ObservableProperty] private decimal _shownOverdue;

    public bool IsEmpty => TotalCount == 0;
    public bool HasNoMatch => TotalCount > 0 && Rows.Count == 0;

    partial void OnSearchChanged(string value) => Apply();
    partial void OnStatusFilterChanged(string value) => Apply();
    partial void OnSelectedChanged(BorrowerSummary? value)
    {
        SelectedLoans = value == null || _snap == null
            ? Array.Empty<LoanSummary>()
            : _snap.Loans.Where(l => l.Loan.BorrowerId == value.Borrower.Id).ToList();
        EditCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        NewLoanCommand.NotifyCanExecuteChanged();
    }

    public override void Load()
    {
        _snap = _lending.Snapshot();
        TotalCount = _snap.Borrowers.Count;
        Apply();
    }

    private void Apply()
    {
        if (_snap == null) return;
        long? keep = Selected?.Borrower.Id;
        string s = Search.Trim();
        Rows = _snap.Borrowers
            .Where(b => StatusFilter == "All" || b.Status.ToString() == StatusFilter)
            .Where(b => s.Length == 0 || Text.Has(b.Borrower.Name, s) || Text.Has(b.Borrower.Phone, s)
                        || Text.Has(b.Borrower.Address, s) || Text.Has(b.Borrower.Notes, s))
            .ToList();
        ShownOwed = Rows.Sum(r => r.Owed);
        ShownOverdue = Rows.Sum(r => r.Overdue);
        Selected = Rows.FirstOrDefault(r => r.Borrower.Id == keep) ?? Rows.FirstOrDefault();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasNoMatch));
    }

    private bool HasSelection() => Selected != null;

    [RelayCommand]
    private void ClearFilters()
    {
        Search = "";
        StatusFilter = "All";
    }

    [RelayCommand]
    private Task New() => _actions.EditBorrower(null);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task Edit() => _actions.EditBorrower(Selected!.Borrower);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task Delete() => _actions.DeleteBorrower(Selected!);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task NewLoan() => _actions.EditLoan(null, Selected!.Borrower.Id);
}

// ==================================================================== loans

public sealed partial class LoansViewModel : PageViewModel
{
    private readonly LendingService _lending;
    private readonly LendingActions _actions;
    private LendingSnapshot? _snap;

    public LoansViewModel(LendingService lending, LendingActions actions)
    {
        _lending = lending;
        _actions = actions;
    }

    [ObservableProperty] private string _search = "";
    /// <summary>"All", "Open" (not paid) or a <see cref="LoanStatus"/> name.</summary>
    [ObservableProperty] private string _statusFilter = "Open";
    [ObservableProperty] private IReadOnlyList<LoanSummary> _rows = Array.Empty<LoanSummary>();
    [ObservableProperty] private LoanSummary? _selected;
    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private decimal _shownBalance;
    [ObservableProperty] private decimal _shownOverdue;

    public bool IsEmpty => TotalCount == 0;
    public bool HasNoMatch => TotalCount > 0 && Rows.Count == 0;

    /// <summary>Payments of the selected loan, newest first.</summary>
    public IReadOnlyList<Payment> SelectedPayments => Selected?.Payments.Reverse().ToList() ?? (IReadOnlyList<Payment>)Array.Empty<Payment>();

    partial void OnSearchChanged(string value) => Apply();
    partial void OnStatusFilterChanged(string value) => Apply();
    partial void OnSelectedChanged(LoanSummary? value)
    {
        OnPropertyChanged(nameof(SelectedPayments));
        EditCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        RecordPaymentCommand.NotifyCanExecuteChanged();
    }

    public override void Load()
    {
        _snap = _lending.Snapshot();
        TotalCount = _snap.Loans.Count;
        Apply();
    }

    private void Apply()
    {
        if (_snap == null) return;
        long? keep = Selected?.Loan.Id;
        string s = Search.Trim();
        Rows = _snap.Loans
            .Where(l => StatusFilter switch
            {
                "All" => true,
                "Open" => l.Standing.Status != LoanStatus.Paid,
                _ => l.Standing.Status.ToString() == StatusFilter,
            })
            .Where(l => s.Length == 0 || Text.Has(l.BorrowerName, s) || Text.Has(l.Loan.Notes, s)
                        || Text.Has("L-" + l.Loan.Id.ToString("0000"), s))
            .ToList();
        ShownBalance = Rows.Sum(r => r.Standing.Balance);
        ShownOverdue = Rows.Sum(r => r.Standing.OverdueAmount);
        Selected = Rows.FirstOrDefault(r => r.Loan.Id == keep) ?? Rows.FirstOrDefault();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasNoMatch));
    }

    private bool HasSelection() => Selected != null;
    private bool CanPay() => Selected is { Standing.Status: not LoanStatus.Paid };

    [RelayCommand]
    private void ClearFilters()
    {
        Search = "";
        StatusFilter = "All";
    }

    [RelayCommand]
    private Task New() => _actions.EditLoan(null);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task Edit() => _actions.EditLoan(Selected!.Loan);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task Delete() => _actions.DeleteLoan(Selected!);

    [RelayCommand(CanExecute = nameof(CanPay))]
    private Task RecordPayment() => _actions.RecordPayment(Selected!.Loan.Id);

    [RelayCommand]
    private Task DeletePayment(Payment p) => _actions.DeletePayment(p, Selected?.BorrowerName ?? "");
}

// ==================================================================== payments

public sealed partial class PaymentsViewModel : PageViewModel
{
    private readonly LendingService _lending;
    private readonly LendingActions _actions;
    private LendingSnapshot? _snap;

    public PaymentsViewModel(LendingService lending, LendingActions actions)
    {
        _lending = lending;
        _actions = actions;
    }

    [ObservableProperty] private string _search = "";
    /// <summary>All, ThisMonth, LastMonth, ThisYear.</summary>
    [ObservableProperty] private string _period = "All";
    [ObservableProperty] private IReadOnlyList<PaymentRow> _rows = Array.Empty<PaymentRow>();
    [ObservableProperty] private PaymentRow? _selected;
    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private decimal _shownTotal;

    public bool IsEmpty => TotalCount == 0;
    public bool HasNoMatch => TotalCount > 0 && Rows.Count == 0;

    partial void OnSearchChanged(string value) => Apply();
    partial void OnPeriodChanged(string value) => Apply();
    partial void OnSelectedChanged(PaymentRow? value) => DeleteCommand.NotifyCanExecuteChanged();

    public override void Load()
    {
        _snap = _lending.Snapshot();
        TotalCount = _snap.Payments.Count;
        Apply();
    }

    /// <summary>Is <paramref name="d"/> inside the period, counted from <paramref name="today"/>?</summary>
    public static bool InPeriod(DateOnly d, string period, DateOnly today)
    {
        var lastMonth = today.AddMonths(-1);
        return period switch
        {
            "ThisMonth" => d.Year == today.Year && d.Month == today.Month,
            "LastMonth" => d.Year == lastMonth.Year && d.Month == lastMonth.Month,
            "ThisYear" => d.Year == today.Year,
            _ => true,
        };
    }

    private void Apply()
    {
        if (_snap == null) return;
        long? keep = Selected?.Payment.Id;
        string s = Search.Trim();
        Rows = _snap.Payments
            .Where(p => InPeriod(p.Payment.Date, Period, _snap.Today))
            .Where(p => s.Length == 0 || Text.Has(p.Loan.BorrowerName, s) || Text.Has(p.Payment.Note, s)
                        || Text.Has("L-" + p.Loan.Loan.Id.ToString("0000"), s))
            .ToList();
        ShownTotal = Rows.Sum(r => r.Payment.Amount);
        Selected = Rows.FirstOrDefault(r => r.Payment.Id == keep);
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasNoMatch));
    }

    [RelayCommand]
    private void ClearFilters()
    {
        Search = "";
        Period = "All";
    }

    [RelayCommand]
    private Task New() => _actions.RecordPayment();

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private Task Delete() => _actions.DeletePayment(Selected!.Payment, Selected.Loan.BorrowerName);

    private bool CanDelete() => Selected != null;
}

// ==================================================================== settings

public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly AppSettings _settings;
    private readonly Database _db;
    private bool _loading;

    public SettingsViewModel(AppSettings settings, Database db)
    {
        _settings = settings;
        _db = db;
    }

    [ObservableProperty] private string _theme = AppSettings.ThemeSystem;
    [ObservableProperty] private string _language = "en";
    [ObservableProperty] private string _currencySymbol = "$";

    public string DataFile => _db.FilePath;

    public override void Load()
    {
        _loading = true;
        Theme = _settings.Theme;
        Language = _settings.Language;
        CurrencySymbol = _settings.CurrencySymbol;
        _loading = false;
    }

    partial void OnThemeChanged(string value)
    {
        if (!_loading) _settings.SetTheme(value);
    }

    partial void OnLanguageChanged(string value)
    {
        if (!_loading && value != _settings.Language) _settings.SetLanguage(value);
    }

    partial void OnCurrencySymbolChanged(string value)
    {
        if (!_loading) _settings.SetCurrencySymbol(value);
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        var folder = Path.GetDirectoryName(_db.FilePath);
        if (folder != null && Directory.Exists(folder))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }
}
