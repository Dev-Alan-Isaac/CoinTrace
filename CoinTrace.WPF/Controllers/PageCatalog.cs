using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.Services
{
    /// <summary>One sidebar page: the id is also the saved "last page" (it equals the old sidebar button name).</summary>
    public sealed record PageInfo(string Id, string Section, PackIconKind Icon, string NameKey, string DescKey);

    /// <summary>
    /// The one list of pages and sections. The sidebar, the Home page and the header (icon, section)
    /// are all built from it, like Smart Tools' tool catalog. To add a page: add a line here, create the
    /// view in <c>MainWindow</c>, and add its two strings to both language files.
    /// </summary>
    public static class PageCatalog
    {
        public const string HomeId = "BtnHome";
        public const string SettingsId = "BtnSettings";

        public const string Lending = "Lending";
        public const string Personal = "Personal";
        public const string Tools = "Tools";

        /// <summary>Sections in sidebar order.</summary>
        public static readonly IReadOnlyList<string> Sections = new[] { Lending, Personal, Tools };

        /// <summary>Upper-case title used for the sidebar header and the Home card heading.</summary>
        public static string SectionTitleKey(string section) => section switch
        {
            Lending => "Str_Nav_Lending",
            Personal => "Str_Nav_Personal",
            _ => "Str_Nav_Tools",
        };

        /// <summary>Sentence-case name used in the header breadcrumb.</summary>
        public static string SectionNameKey(string section) => section switch
        {
            Lending => "Str_Shell_SecLending",
            Personal => "Str_Shell_SecPersonal",
            _ => "Str_Shell_SecTools",
        };

        public static PackIconKind SectionIcon(string section) => section switch
        {
            Lending => PackIconKind.HandCoinOutline,
            Personal => PackIconKind.WalletOutline,
            _ => PackIconKind.ToolboxOutline,
        };

        public static readonly IReadOnlyList<PageInfo> All = new[]
        {
            new PageInfo("BtnBorrower", Lending, PackIconKind.AccountGroup, "Str_Nav_Borrowers", "Str_Nav_ManageYourBorrowers"),
            new PageInfo("BtnLoans", Lending, PackIconKind.CashMultiple, "Str_Nav_Loans", "Str_Nav_LoansPaymentsAndBalances"),
            new PageInfo("BtnDeposits", Lending, PackIconKind.BankTransferIn, "Str_Nav_Deposits", "Str_Nav_Deposits"),
            new PageInfo("BtnLendReport", Lending, PackIconKind.ChartBar, "Str_Nav_LendingReport", "Str_Nav_LentCollectedInterestAndWhat"),

            new PageInfo("BtnIncome", Personal, PackIconKind.CashPlus, "Str_Nav_Income", "Str_Nav_SalarySideJobsSales"),
            new PageInfo("BtnExpenses", Personal, PackIconKind.CartOutline, "Str_Nav_Expenses", "Str_Nav_YourPersonalSpending"),
            new PageInfo("BtnSavings", Personal, PackIconKind.PiggyBankOutline, "Str_Nav_Savings", "Str_Nav_SavingsAndGoals"),
            new PageInfo("BtnAccounts", Personal, PackIconKind.WalletOutline, "Str_Nav_Accounts", "Str_Nav_CashBankAndEWallet"),
            new PageInfo("BtnDebts", Personal, PackIconKind.CreditCardClockOutline, "Str_Nav_Debts", "Str_Nav_CreditCardsAndLoansYou"),
            new PageInfo("BtnNetWorth", Personal, PackIconKind.ChartLine, "Str_Nav_NetWorth", "Str_Nav_EverythingYouOwnMinusEverything"),
            new PageInfo("BtnReports", Personal, PackIconKind.ChartDonut, "Str_Nav_PersonalReport", "Str_Nav_SpendingBillsAndSavings"),

            new PageInfo("BtnCalcHome", Tools, PackIconKind.Hammer, "Str_Nav_HomeConstruction", "Str_Nav_AreasTilesConcreteBlocksPlaster"),
            new PageInfo("BtnCalcLoans", Tools, PackIconKind.CashMultiple, "Str_Nav_LoansMoney", "Str_Nav_MortgageLoansSavingsPlansBudgets"),
            new PageInfo("BtnCalcVehicles", Tools, PackIconKind.Car, "Str_Nav_Vehicles", "Str_Nav_VehicleAffordabilityFuelTripAnd"),
            new PageInfo("BtnCalcHousehold", Tools, PackIconKind.HomeLightningBolt, "Str_Nav_Household", "Str_Nav_ElectricityAndWaterBills"),
            new PageInfo("BtnProjects", Tools, PackIconKind.ClipboardTextOutline, "Str_Nav_ProjectEstimator", "Str_Nav_ProjectEstimatesMaterialsLaborTotal"),
        };
    }
}
