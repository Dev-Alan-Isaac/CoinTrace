# Graph Report - CoinTrace.WPF  (2026-10-16)

## Corpus Check
- 95 files · ~247,358 words
- Verdict: corpus is large enough that graph structure adds value.
- Unclassified: 2 file(s) not represented in the graph (top: .ico 1, .manifest 1)

## Summary
- 4079 nodes · 9007 edges · 197 communities (168 shown, 29 thin omitted)
- Extraction: 95% EXTRACTED · 5% INFERRED · 0% AMBIGUOUS · INFERRED: 410 edges (avg confidence: 0.85)
- Token cost: 0 input · 0 output

## Community Hubs (Navigation)
- Namespaces & Calc Catalog
- Expenses View UI
- Savings View UI
- JSON Data Reader
- Loans View UI
- Loan Details Panel UI
- Deposits View UI
- Settings View UI
- Debts View UI
- Finance Model
- Projects View UI
- Borrower View UI
- Debts View Code-behind
- Accounts View UI
- Savings View Code-behind
- Loan Model
- Memorial View & Converters
- Loans View Code-behind
- Calc Catalog
- Accounts View Code-behind
- Calculators View UI
- Settings View Code-behind
- Expense Model
- Projects View Code-behind
- Collateral Manager
- Project Model
- Deposits View Code-behind
- PDF Exporter
- Main Window Shell
- Income View UI
- Backup Service
- App Settings Store
- Borrower Manager
- Calc Framework
- Deposit Manager
- Calc Framework (2)
- Expenses View Code-behind
- Report Calculator
- Main Window Code-behind
- Borrower View Code-behind
- Export Document
- Savings Model
- Main Window Code-behind (2)
- Loan Schedule
- Net Worth View UI
- Loan Manager
- Finance Model (2)
- Savings Model (2)
- Loan Details Panel Code-behind
- Savings View UI (2)
- Calc Catalog (2)
- Savings Manager
- Finance Calculators
- Income View Code-behind
- Calculators View Code-behind
- Calc Catalog (3)
- Finance Calculators (2)
- Expense Model (2)
- Settings View Code-behind (2)
- Borrower View UI (2)
- Finance Model (3)
- Personal Report UI
- Finance Model (4)
- Debts View UI (2)
- Expenses View UI (2)
- Loans View UI (2)
- Projects View UI (2)
- Controls UI
- Borrower Model
- Report Calculator (2)
- Report Calculator (3)
- Calculators View Code-behind (2)
- Expenses View UI (3)
- Dialog Styles UI
- Pin Service
- Project Model (2)
- Lend Report UI
- Theme Manager
- Personal Report UI (2)
- Projects View UI (3)
- Json List Store
- Ui Motion
- Borrower Model (2)
- Calc Framework (3)
- Net Worth View Code-behind
- Reminder Card UI
- Finance Model (5)
- Format Converters
- Borrower Model (3)
- Calc Framework (4)
- Fmt
- Loan Model (2)
- Loans View Code-behind (2)
- Accounts View UI (2)
- Contact Developer View UI
- Lend Report UI (2)
- Export Document (2)
- Report Controls
- Calculators View Code-behind (3)
- Income View UI (2)
- Loans View UI (3)
- Savings View UI (3)
- Export Document (3)
- Calc Framework (5)
- Expense Model (3)
- Finance Model (6)
- Lend Report Code-behind
- Main Window Code-behind (3)
- Calculators View UI (2)
- Finance Calculators (3)
- Finance Model (7)
- Savings Model (3)
- Deposit Model
- Personal Report Code-behind
- Photo Helper
- Loan Documents
- Finance Model (8)
- Controls UI (2)
- Deposits View UI (2)
- Loan Details Panel UI (2)
- Settings View UI (2)
- Account Picker
- Savings Model (4)
- Debts View UI (3)
- Income View UI (3)
- Loans View UI (4)
- Coin Trace. W P F.csproj
- Borrower Model (4)
- Calc Framework (6)
- Collateral Model
- Finance Calculators (4)
- Controls UI (3)
- Controls UI (4)
- Loan Details Panel UI (3)
- Loan Details Panel UI (4)
- Finance Managers
- Finance Model (9)
- Borrower View UI (3)
- Settings View UI (3)
- Calc Catalog (4)
- Calc Catalog (5)
- Calc Catalog (6)
- Calc Catalog (7)
- Calc Catalog (8)
- Calc Catalog (9)
- Expense Model (4)
- Report Calculator (4)
- Expenses View Code-behind (2)
- Controls UI (5)
- Deposit Manager (2)
- Expense Model (5)
- Finance Model (10)
- Project Model (3)
- Projects View UI (4)
- Accounts View UI (3)
- Calculators View Code-behind (4)
- Calculators View UI (3)
- Expenses View UI (4)
- Loan Details Panel UI (5)
- Settings View UI (4)
- Controls UI (6)
- Controls UI (7)
- Controls UI (8)
- Controls UI (9)
- Controls UI (10)
- Borrower View Code-behind (2)
- Calculators View UI (4)
- Loan Details Panel Code-behind (2)
- Settings View Code-behind (3)
- Expenses View UI (5)
- Controls UI (11)
- Controls UI (12)
- Lend Report UI (3)
- Lend Report UI (4)
- Loans View UI (5)
- Personal Report UI (3)
- Settings View UI (5)
- en UI
- es UI
- Controls UI (13)
- Dark UI
- Light UI
- Lend Report UI (5)
- Lend Report UI (6)
- Lend Report UI (7)
- Lend Report UI (8)
- Lend Report UI (9)
- Lend Report UI (10)
- Lend Report UI (11)
- Lend Report UI (12)
- Lend Report UI (13)
- Loans View UI (6)
- Personal Report UI (4)
- Personal Report UI (5)
- Personal Report UI (6)

## God Nodes (most connected - your core abstractions)
1. `UserControl` - 113 edges
2. `Loan` - 111 edges
3. `UserControl` - 107 edges
4. `UserControl` - 102 edges
5. `UserControl` - 95 edges
6. `UserControl` - 91 edges
7. `UserControl` - 91 edges
8. `UserControl` - 88 edges
9. `UserControl` - 77 edges
10. `LoansView` - 76 edges

## Surprising Connections (you probably didn't know these)
- `SettingsView` --references--> `BackupService`  [EXTRACTED]
  View/SettingsView.xaml.cs → Controllers/BackupService.cs
- `BorrowerView` --references--> `BorrowerManager`  [EXTRACTED]
  View/BorrowerView.xaml.cs → Controllers/BorrowerManager.cs
- `LoansView` --references--> `BorrowerManager`  [EXTRACTED]
  View/LoansView.xaml.cs → Controllers/BorrowerManager.cs
- `Borrower` --inherits--> `ObservableObject`  [EXTRACTED]
  Models/BorrowerModel.cs → Controllers/BorrowerModel.cs
- `Deposit` --inherits--> `ObservableObject`  [EXTRACTED]
  Models/DepositModel.cs → Controllers/BorrowerModel.cs

## Import Cycles
- None detected.

## Communities (197 total, 29 thin omitted)

### Community 0 - "Namespaces & Calc Catalog"
Cohesion: 0.05
Nodes (35): Application, App, ControllersNamespace, DataPaths, Folder, Smart_Tools.WPF.Controllers, CoinTrace.WPF.View, CoinTrace.WPF.Services (+27 more)

### Community 1 - "Expenses View UI"
Cohesion: 0.03
Nodes (86): Level, Limit, Repeat, RepeatLabel, Spent, StatusText, Badge, BadgeText (+78 more)

### Community 2 - "Savings View UI"
Cohesion: 0.03
Nodes (84): TargetDate, Badge, BadgeText, BarOverall, Bd, DeleteConfirmCard, Dot, EmptyState (+76 more)

### Community 3 - "JSON Data Reader"
Cohesion: 0.06
Nodes (37): NetWorthCalculator, NetWorthHistory, FilePath, Instance, Snapshots, NetWorthBreakdown, Accounts, Assets (+29 more)

### Community 4 - "Loans View UI"
Cohesion: 0.04
Nodes (77): AmountPaid, Borrower.DisplayId, EnumText, EndDate, IsDueSoon, Principal, Priority, StartDate (+69 more)

### Community 5 - "Loan Details Panel UI"
Cohesion: 0.04
Nodes (68): PhotoThumb, EstimatedValue, Fee, Left, Number, Paid, PaidOn, PhotoPath (+60 more)

### Community 6 - "Deposits View UI"
Cohesion: 0.04
Nodes (61): Loan.Borrower.DisplayId, Loan.Borrower.Name, Loan.DisplayId, Loan.DisplayName, Bd, BtnCancelDelete, BtnClearFilters, BtnDeleteDeposit (+53 more)

### Community 7 - "Settings View UI"
Cohesion: 0.05
Nodes (60): CreatedText, FileName, Path, SizeText, Bd, ConfirmCard, ConfirmIcon, ConfirmIconBadge (+52 more)

### Community 8 - "Debts View UI"
Cohesion: 0.05
Nodes (58): Debt.Name, IsPaidOff, KindIcon, Lender, MinimumPayment, Order, PaidOffDate, DebtEditorCard (+50 more)

### Community 9 - "Finance Model"
Cohesion: 0.06
Nodes (38): DebtManager, Debts, Entries, Instance, Open, TotalOwed, Debt, Balance (+30 more)

### Community 10 - "Projects View UI"
Cohesion: 0.06
Nodes (57): GrandTotal, LineCount, Quantity, Unit, UnitCost, Bd, DeleteConfirmCard, EmptyState (+49 more)

### Community 11 - "Borrower View UI"
Cohesion: 0.05
Nodes (56): Address, Contact, StatusText, LoanCount, Reliability.Label, Reliability.Rating, Reliability.Summary, Badge (+48 more)

### Community 12 - "Debts View Code-behind"
Cohesion: 0.07
Nodes (24): DebtEntryKind, Charge, Interest, Payment, BtnAddDebt, BtnCancelDelete, BtnCharge, BtnConfirmDelete (+16 more)

### Community 13 - "Accounts View UI"
Cohesion: 0.06
Nodes (52): BalanceAfter, Detail, IsArchived, IsOut, SourceLabel, AccountEditorCard, Bal, Bd (+44 more)

### Community 14 - "Savings View Code-behind"
Cohesion: 0.06
Nodes (17): BtnAddGoal, BtnDeleteEntry, BtnEditGoal, BtnMoneyFill, CmbGoalType, DataGridEntries, DataGridGoals, DpGoalDate (+9 more)

### Community 15 - "Loan Model"
Cohesion: 0.04
Nodes (41): ObservableObject, Loan, AccountId, AmountPaid, Borrower, BorrowerId, DaysLeft, DisplayId (+33 more)

### Community 16 - "Memorial View & Converters"
Cohesion: 0.06
Nodes (25): AccountNameConverter, DateConverter, MoneyConverter, PhotoThumbConverter, BorrowerStatusTextConverter, EnumTextConverter, BackgroundOverlay, BtnBack (+17 more)

### Community 17 - "Loans View Code-behind"
Cohesion: 0.10
Nodes (10): BtnConfirmDelete, DataGridLoans, RbPlanInstallments, RbPlanSingle, LoansView, IsOverlayOpen, PlanIsInstallments, SelectedFrequency (+2 more)

### Community 18 - "Calc Catalog"
Cohesion: 0.05
Nodes (48): BudgetAnalyzerCalc, CanUseMyData, Description, Group, Icon, Id, Name, DiscountVatCalc (+40 more)

### Community 19 - "Accounts View Code-behind"
Cohesion: 0.08
Nodes (21): BtnAccConfirm, BtnAddAccount, BtnAdjust, BtnCancelDelete, BtnConfirmDelete, BtnDeleteAccount, BtnEditAccount, BtnExport (+13 more)

### Community 20 - "Calculators View UI"
Cohesion: 0.07
Nodes (45): QuantityText, Bd, BorderWarning, DebtCard, GoalCard, GridLines, IconCalc, LblCreateGoal (+37 more)

### Community 21 - "Settings View Code-behind"
Cohesion: 0.11
Nodes (11): Loc, CmbAutoLock, CmbCurrency, CmbDateFormat, CmbKeep, Choice, Label, Value (+3 more)

### Community 22 - "Expense Model"
Cohesion: 0.08
Nodes (27): ExpenseManager, Expenses, FilePath, Instance, ExpenseStore, Expenses, NextId, Expense (+19 more)

### Community 23 - "Projects View Code-behind"
Cohesion: 0.10
Nodes (6): DataGridLines, ProjectsView, IsOverlayOpen, Selected, SelectedLines, DataGrid

### Community 24 - "Collateral Manager"
Cohesion: 0.09
Nodes (23): CollateralManager, FilePath, Instance, Items, PhotosFolder, CollateralStore, Items, NextId (+15 more)

### Community 25 - "Project Model"
Cohesion: 0.07
Nodes (28): ProjectManager, Instance, Projects, Project, BeforeTax, Client, Contingency, ContingencyPercent (+20 more)

### Community 26 - "Deposits View Code-behind"
Cohesion: 0.10
Nodes (11): DepositIssue, BtnAddDeposit, BtnConfirmDelete, BtnConfirmDeposit, BtnEditDeposit, DataGridDeposits, DpDepositDate, DepositsView (+3 more)

### Community 27 - "PDF Exporter"
Cohesion: 0.10
Nodes (17): Fonts, Body, Bold, FactValue, Heading, Small, Text, Title (+9 more)

### Community 28 - "Main Window Shell"
Cohesion: 0.08
Nodes (41): ActiveWash, Bd, BreadcrumbDot, ContentRoot, HeaderLending, HeaderPersonal, HeaderTools, HoverOverlay (+33 more)

### Community 29 - "Income View UI"
Cohesion: 0.07
Nodes (41): DeleteConfirmCard, EditorCard, EmptyState, ListByCategory, OverlayScrim, TxtDeleteError, TxtDeleteMessage, TxtDeleteTitle (+33 more)

### Community 30 - "Backup Service"
Cohesion: 0.07
Nodes (24): BackupInfo, Created, CreatedText, FileName, Kind, KindLabel, Path, SizeBytes (+16 more)

### Community 31 - "App Settings Store"
Cohesion: 0.06
Nodes (33): AppSettingsStore, AutoBackup, AutoLockMinutes, BackupFolder, BackupKeepCount, CurrencySymbol, DateFormat, FilePath (+25 more)

### Community 32 - "Borrower Manager"
Cohesion: 0.08
Nodes (24): BorrowerManager, Borrowers, FilePath, Instance, BorrowerStore, Borrowers, NextId, Borrower (+16 more)

### Community 33 - "Calc Framework"
Cohesion: 0.14
Nodes (13): CalcOutput, Debt, Goal, Lines, ProjectLines, Summary, Warning, CalcValues (+5 more)

### Community 34 - "Deposit Manager"
Cohesion: 0.11
Nodes (16): DepositManager, Deposits, FilePath, Instance, DepositStore, Deposits, NextId, Deposit (+8 more)

### Community 35 - "Calc Framework (2)"
Cohesion: 0.07
Nodes (30): Qty, Area, AreaPerLiquid, Choice, Count, Days, Distance, Energy (+22 more)

### Community 36 - "Expenses View Code-behind"
Cohesion: 0.11
Nodes (3): DueOrder, ExpensesView, IsOverlayOpen

### Community 37 - "Report Calculator"
Cohesion: 0.10
Nodes (24): DateRange, From, Label, To, MonthPoint, A, B, Label (+16 more)

### Community 38 - "Main Window Code-behind"
Cohesion: 0.09
Nodes (3): PbUnlock, MainWindow, PasswordBox

### Community 39 - "Borrower View Code-behind"
Cohesion: 0.15
Nodes (4): DataGridBorrowers, BorrowerView, IsOverlayOpen, DataGrid

### Community 40 - "Export Document"
Cohesion: 0.16
Nodes (8): ExportDocument, FileBaseName, FileName, Portrait, Sections, Subtitle, Title, ProjectQuote

### Community 41 - "Savings Model"
Cohesion: 0.07
Nodes (28): SavingsGoal, CreatedAt, DisplayId, ExpectedByToday, Id, IsReached, MonthsLeft, Name (+20 more)

### Community 42 - "Main Window Code-behind (2)"
Cohesion: 0.09
Nodes (15): BtnAccounts, BtnBorrower, BtnCalculators, BtnDebts, BtnDeposits, BtnExpenses, BtnIncome, BtnLendReport (+7 more)

### Community 43 - "Loan Schedule"
Cohesion: 0.09
Nodes (17): LoanSchedule, ReminderTone, Firm, Friendly, Result, Installments, LateFees, Overpaid (+9 more)

### Community 44 - "Net Worth View UI"
Cohesion: 0.09
Nodes (30): Change, IsDown, Month, NetWorth, Owe, Own, ChartTrend, DataGridHistory (+22 more)

### Community 45 - "Loan Manager"
Cohesion: 0.10
Nodes (15): LoanManager, Borrowers, FilePath, Instance, Loans, LoansChanged, OverdueCount, TotalCollected (+7 more)

### Community 46 - "Finance Model (2)"
Cohesion: 0.10
Nodes (22): AccountManager, Accounts, Active, Instance, Movements, TotalBalance, Transfers, Account (+14 more)

### Community 47 - "Savings Model (2)"
Cohesion: 0.12
Nodes (12): SavingsEntry, AccountId, Amount, Date, DisplayId, Goal, GoalId, Id (+4 more)

### Community 48 - "Loan Details Panel Code-behind"
Cohesion: 0.18
Nodes (3): LoanDetailsPanel, IsInnerOpen, Loan

### Community 49 - "Savings View UI (2)"
Cohesion: 0.08
Nodes (17): SavingsEntryKind, Deposit, Withdrawal, BtnAddMoney, BtnCancelDelete, BtnCollapseOptions, BtnConfirmGoal, BtnConfirmMoney (+9 more)

### Community 50 - "Calc Catalog (2)"
Cohesion: 0.08
Nodes (23): CalcCatalog, All, PaintCalc, Description, Group, Icon, Id, Name (+15 more)

### Community 51 - "Savings Manager"
Cohesion: 0.11
Nodes (15): EntryStore, Entries, NextId, GoalStore, Goals, NextId, SavingsManager, Entries (+7 more)

### Community 52 - "Finance Calculators"
Cohesion: 0.10
Nodes (20): DebtPlanner, DebtResult, Debt, InterestPaid, Order, PaidOffDate, PaidOffMonth, PayoffStrategy (+12 more)

### Community 53 - "Income View Code-behind"
Cohesion: 0.15
Nodes (4): DataGridIncome, IncomeView, IsOverlayOpen, DataGrid

### Community 54 - "Calculators View Code-behind"
Cohesion: 0.13
Nodes (8): BtnReset, BtnUseMyData, ListCalcs, TxtSearch, CalculatorsView, IsOverlayOpen, Values, ListBox

### Community 55 - "Calc Catalog (3)"
Cohesion: 0.08
Nodes (24): ConcreteCalc, Description, Group, Icon, Id, Name, FuelCostCalc, Description (+16 more)

### Community 56 - "Finance Calculators (2)"
Cohesion: 0.09
Nodes (22): AccountMovement, AccountId, Amount, BalanceAfter, Date, Description, Detail, IsEditableHere (+14 more)

### Community 57 - "Expense Model (2)"
Cohesion: 0.09
Nodes (21): ExpenseCategory, CreditCard, Education, Electricity, Groceries, Health, Insurance, Internet (+13 more)

### Community 58 - "Settings View Code-behind (2)"
Cohesion: 0.09
Nodes (10): BtnBackupNow, BtnCancelConfirm, BtnCollapseOptions, BtnConfirm, BtnConfirmPin, BtnDefaultBackupFolder, BtnLockNow, BtnRemovePin (+2 more)

### Community 59 - "Borrower View UI (2)"
Cohesion: 0.11
Nodes (13): BtnAddBorrower, BtnCancelDelete, BtnClearFilters, BtnConfirmBorrower, BtnConfirmDelete, BtnDeleteBorrower, BtnEditBorrower, BtnEmptyRegister (+5 more)

### Community 60 - "Finance Model (3)"
Cohesion: 0.13
Nodes (16): IncomeManager, FilePath, Incomes, Instance, Income, AccountId, Amount, Category (+8 more)

### Community 61 - "Personal Report UI"
Cohesion: 0.09
Nodes (23): TxtBillsEmpty, TxtBillsSub, TxtCategorySub, TxtChartSub, TxtCollectedSub, TxtDueSoon, TxtDueSoonSub, TxtGoalsReached (+15 more)

### Community 62 - "Finance Model (4)"
Cohesion: 0.14
Nodes (11): AccountTransfer, Amount, Date, DisplayId, Fee, FromAccountId, Id, IsTransfer (+3 more)

### Community 63 - "Debts View UI (2)"
Cohesion: 0.12
Nodes (18): CmbDebtKind, CmbEntryAccount, CmbEntryDebt, DpDebtStart, DpEntryDate, TxtDebtBalance, TxtDebtDueDay, TxtDebtLender (+10 more)

### Community 64 - "Expenses View UI (2)"
Cohesion: 0.11
Nodes (14): ChkExpensePaid, CmbCategoryFilter, CmbExpenseCategory, CmbExpenseRepeat, CmbPayAccount, CmbPeriodFilter, CmbStatusFilter, TxtExpenseAmount (+6 more)

### Community 65 - "Loans View UI (2)"
Cohesion: 0.14
Nodes (19): CmbLoanAccount, CmbLoanBorrower, CmbLoanPriority, CmbPayAccount, CmbPriorityFilter, CmbStatusFilter, TxtGraceDays, TxtInstallmentCount (+11 more)

### Community 66 - "Projects View UI (2)"
Cohesion: 0.12
Nodes (19): CmbLineCategory, CmbLineUnit, DpGoalDate, TxtGoalName, TxtGoalTarget, TxtLineDescription, TxtLineQuantity, TxtLineUnitCost (+11 more)

### Community 67 - "Controls UI"
Cohesion: 0.15
Nodes (20): ActualWidth, Content, IsNowPlaying, Tag, Box, Grip, HeaderBd, HoverWash (+12 more)

### Community 68 - "Borrower Model"
Cohesion: 0.10
Nodes (21): Installment, Amount, DaysLate, DueDate, Fee, IsLate, IsPaid, Left (+13 more)

### Community 69 - "Report Calculator (2)"
Cohesion: 0.10
Nodes (19): LendingReport, ActiveLoans, BorrowersOwing, ByStatus, CollectedInPeriod, CollectionRate, DepositsInPeriod, InterestEarnedInPeriod (+11 more)

### Community 70 - "Report Calculator (3)"
Cohesion: 0.10
Nodes (21): PersonalReport, BillsPaidInPeriod, ByCategory, CollectedInPeriod, DueInPeriod, DueNext30Days, GoalCount, Goals (+13 more)

### Community 71 - "Calculators View Code-behind (2)"
Cohesion: 0.12
Nodes (11): BtnAddDebt, BtnAddToProject, BtnCreateGoal, BtnDebtConfirm, BtnExport, BtnGoalConfirm, BtnProjectConfirm, ProjectChoice (+3 more)

### Community 72 - "Expenses View UI (3)"
Cohesion: 0.10
Nodes (14): BtnAddExpense, BtnCancelDelete, BtnCollapseOptions, BtnConfirmDelete, BtnConfirmExpense, BtnConfirmPay, BtnDeleteExpense, BtnEditExpense (+6 more)

### Community 73 - "Dialog Styles UI"
Cohesion: 0.10
Nodes (19): BalanceText, Bd, Icon, PART_Button, PART_ContentHost, PART_Popup, PART_Root, PART_TextBox (+11 more)

### Community 74 - "Pin Service"
Cohesion: 0.20
Nodes (4): PinService, FailedAttempts, HasPin, Instance

### Community 75 - "Project Model (2)"
Cohesion: 0.14
Nodes (13): ProjectLine, Category, CategoryColor, CategoryIcon, CategoryLabel, Description, Id, Quantity (+5 more)

### Community 76 - "Lend Report UI"
Cohesion: 0.10
Nodes (20): TxtAttentionEmpty, TxtAttentionSub, TxtBorrowersOwingSub, TxtChartSub, TxtCollected, TxtCollectedAll, TxtCollectedAllSub, TxtCollectedSub (+12 more)

### Community 77 - "Theme Manager"
Cohesion: 0.19
Nodes (5): LanguageManager, ThemeManager, CurrentTheme, DarkThemeUri, LightThemeUri

### Community 78 - "Personal Report UI (2)"
Cohesion: 0.11
Nodes (18): TxtCollected, TxtGoalsEmpty, UserControl, Amount, CategoryColor, CategoryIcon, CategoryLabel, Date (+10 more)

### Community 79 - "Projects View UI (3)"
Cohesion: 0.11
Nodes (16): BtnAddLine, BtnCancelDelete, BtnDeleteLine, BtnDeleteProject, BtnDuplicateProject, BtnEditLine, BtnEditProject, BtnExport (+8 more)

### Community 80 - "Json List Store"
Cohesion: 0.16
Nodes (4): JsonListStore, FilePath, IsLoaded, Items

### Community 82 - "Borrower Model (2)"
Cohesion: 0.11
Nodes (16): BorrowerBalanceFilter, Any, HasLoans, NoLoans, OwesMoney, OwesNothing, BorrowerFilter, IsActive (+8 more)

### Community 83 - "Calc Framework (3)"
Cohesion: 0.12
Nodes (13): PersonalLoanCalc, Description, Group, Icon, Id, Name, DebtSuggestion, Balance (+5 more)

### Community 84 - "Net Worth View Code-behind"
Cohesion: 0.13
Nodes (13): BtnExport, BtnSnapshot, OverlayScrim, HistoryRow, Change, IsDown, Month, NetWorth (+5 more)

### Community 85 - "Reminder Card UI"
Cohesion: 0.16
Nodes (12): BtnCopy, RbFirm, RbFriendly, TxtCopied, TxtMessage, TxtReminderSubtitle, UserControl, ReminderCard (+4 more)

### Community 86 - "Finance Model (5)"
Cohesion: 0.12
Nodes (17): BudgetLevel, Ok, Over, Warning, BudgetLine, BarPercent, BillCount, Category (+9 more)

### Community 87 - "Format Converters"
Cohesion: 0.17
Nodes (9): GroupedBarChart, SeriesAName, SeriesBName, RankedBarList, EmptyText, ReportColors, RankedBarList, EmptyText (+1 more)

### Community 88 - "Borrower Model (3)"
Cohesion: 0.12
Nodes (16): BorrowerReliability, AverageDaysLate, CurrentlyLate, DueCount, Label, LateCount, OnTimeCount, Rating (+8 more)

### Community 89 - "Calc Framework (4)"
Cohesion: 0.13
Nodes (13): ProjectLineCategory, Equipment, Labor, Material, Other, ProjectLineSuggestion, Category, Description (+5 more)

### Community 90 - "Fmt"
Cohesion: 0.14
Nodes (10): ExportKind, Date, Money, Number, Percent, Text, Fmt, Culture (+2 more)

### Community 91 - "Loan Model (2)"
Cohesion: 0.12
Nodes (16): LoanError, EndBeforeStart, FirstDueBeforeStart, FirstDueMissing, GraceRange, InstallmentsRange, InterestNegative, InterestTooHigh (+8 more)

### Community 92 - "Loans View Code-behind (2)"
Cohesion: 0.16
Nodes (6): CmbFrequency, DpEndDate, DpFirstDue, DpPayDate, DpStartDate, DatePicker

### Community 93 - "Accounts View UI (2)"
Cohesion: 0.17
Nodes (14): CmbAccType, CmbFrom, CmbTo, DpAccOpening, DpTrDate, TxtAccName, TxtAccNotes, TxtAccOpening (+6 more)

### Community 94 - "Contact Developer View UI"
Cohesion: 0.20
Nodes (11): BtnContactEmail, BtnContactGitHub, Chrome, TxtContactEmail, TxtContactGitHub, TxtContactStatus, UserControl, ContactDeveloperView (+3 more)

### Community 95 - "Lend Report UI (2)"
Cohesion: 0.13
Nodes (14): Count, NextAmountDue, TxtBorrowersOwing, TxtNetFlow, TxtPeriodHeading, TxtRangeInfo, UserControl, Borrower.Name (+6 more)

### Community 96 - "Export Document (2)"
Cohesion: 0.13
Nodes (14): ExportColumn, Header, IsNumeric, Kind, Weight, ExportSection, Columns, Facts (+6 more)

### Community 98 - "Report Controls"
Cohesion: 0.21
Nodes (4): GroupedBarChart, SeriesAName, SeriesBName, ReportColors

### Community 100 - "Income View UI (2)"
Cohesion: 0.19
Nodes (12): CmbAccount, CmbCategory, CmbCategoryFilter, CmbPeriodFilter, DpDate, TxtAmount, TxtNotes, TxtSearch (+4 more)

### Community 101 - "Loans View UI (3)"
Cohesion: 0.14
Nodes (9): BtnAddLoan, BtnCancelDelete, BtnClearFilters, BtnConfirmLoan, BtnConfirmPayment, BtnExport, BtnToggleFind, PART_Button (+1 more)

### Community 102 - "Savings View UI (3)"
Cohesion: 0.18
Nodes (11): CmbMoneyAccount, CmbMoneyGoal, CmbStatusFilter, TxtGoalNotes, TxtGoalStart, TxtGoalTarget, TxtMoneyAmount, TxtMoneyNote (+3 more)

### Community 104 - "Calc Framework (5)"
Cohesion: 0.15
Nodes (13): CalcInput, Choices, Default, DefaultImperial, DisplayDefault, Hint, Key, Label (+5 more)

### Community 105 - "Expense Model (3)"
Cohesion: 0.15
Nodes (9): ExpenseCategories, All, ExpenseRepeat, Monthly, None, Quarterly, Weekly, Yearly (+1 more)

### Community 106 - "Finance Model (6)"
Cohesion: 0.20
Nodes (9): DebtKind, BankLoan, CreditCard, Family, Other, PersonalLoan, DebtKinds, KindChoice (+1 more)

### Community 107 - "Lend Report Code-behind"
Cohesion: 0.26
Nodes (5): BtnExport, BtnRefresh, LendReport, SelectedPeriod, Button

### Community 108 - "Main Window Code-behind (3)"
Cohesion: 0.18
Nodes (5): BtnContactDeveloper, BtnLock, BtnThemeToggle, BtnUnlock, Button

### Community 109 - "Calculators View UI (2)"
Cohesion: 0.23
Nodes (10): DpGoalDate, TxtDebtBalance, TxtDebtLender, TxtDebtMinimum, TxtDebtName, TxtDebtRate, TxtGoalName, TxtGoalTarget (+2 more)

### Community 110 - "Finance Calculators (3)"
Cohesion: 0.18
Nodes (11): MovementSource, Adjustment, Bill, DebtBorrowed, DebtPayment, FromSavings, Income, LoanOut (+3 more)

### Community 111 - "Finance Model (7)"
Cohesion: 0.18
Nodes (11): IncomeCategory, Allowance, Business, Commission, Gift, Interest, Other, Refund (+3 more)

### Community 112 - "Savings Model (3)"
Cohesion: 0.18
Nodes (11): SavingsGoalType, Business, Car, Education, EmergencyFund, Gadget, House, Other (+3 more)

### Community 113 - "Deposit Model"
Cohesion: 0.18
Nodes (11): DepositError, AlreadyPaid, AmountRequired, AmountTooHigh, DateBeforeLoan, DateFuture, DateMissing, None (+3 more)

### Community 114 - "Personal Report Code-behind"
Cohesion: 0.24
Nodes (7): BtnExport, BtnRefresh, CmbPeriod, PersonalReport, SelectedPeriod, Button, ComboBox

### Community 116 - "Loan Documents"
Cohesion: 0.24
Nodes (6): LoanDocuments, PaymentEffect, Applied, BalanceAfter, BalanceBefore, PaidToDate

### Community 117 - "Finance Model (8)"
Cohesion: 0.27
Nodes (6): AccountTypes, All, IncomeCategories, All, ProjectLineCategories, All

### Community 118 - "Controls UI (2)"
Cohesion: 0.13
Nodes (10): BdShadow, Dash, FocusGlow, Line, PART_ContentHost, PART_DetailsPresenter, ScrollViewer, DataGridDetailsPresenter (+2 more)

### Community 119 - "Deposits View UI (2)"
Cohesion: 0.24
Nodes (8): CmbDepositAccount, CmbDepositLoan, CmbPeriodFilter, TxtDepositAmount, TxtDepositNote, TxtSearch, ComboBox, TextBox

### Community 120 - "Loan Details Panel UI (2)"
Cohesion: 0.24
Nodes (9): CmbColStatus, DpColReceived, DpColReturned, TxtColDescription, TxtColNotes, TxtColValue, ComboBox, DatePicker (+1 more)

### Community 121 - "Settings View UI (2)"
Cohesion: 0.31
Nodes (8): BtnNavAppearance, BtnNavBackup, BtnNavLanguage, BtnNavSecurity, RbThemeDark, RbThemeLight, RbThemeSystem, RadioButton

### Community 122 - "Account Picker"
Cohesion: 0.22
Nodes (6): AccountPicker, AnyAccounts, Choice, BalanceText, Id, Label

### Community 123 - "Savings Model (4)"
Cohesion: 0.22
Nodes (7): Info, Color, Icon, Label, Type, SavingsGoalTypes, All

### Community 124 - "Debts View UI (3)"
Cohesion: 0.31
Nodes (6): RbEntryCharge, RbEntryInterest, RbEntryPayment, RbOrderAval, RbOrderSnow, RadioButton

### Community 125 - "Income View UI (3)"
Cohesion: 0.22
Nodes (7): BtnAddIncome, BtnCancelDelete, BtnConfirm, BtnDeleteIncome, BtnEditIncome, BtnExport, Button

### Community 126 - "Loans View UI (4)"
Cohesion: 0.22
Nodes (8): Badge, Bd, DeleteConfirmCard, FindSidebar, LoanEditorCard, OverlayScrim, PaymentCard, Border

### Community 127 - "Coin Trace. W P F.csproj"
Cohesion: 0.25
Nodes (7): net10.0-windows10.0.17763.0, MaterialDesignColors (5.3.2), MaterialDesignThemes (5.3.2), Microsoft.Toolkit.Uwp.Notifications (7.1.3), Newtonsoft.Json (13.0.4), PDFsharp (6.2.4), Microsoft.NET.Sdk

### Community 128 - "Borrower Model (4)"
Cohesion: 0.25
Nodes (6): BorrowerStatus, Active, Inactive, Overdue, Settled, BorrowerSummary

### Community 129 - "Calc Framework (6)"
Cohesion: 0.25
Nodes (7): CalcResultLine, Label, Main, Note, Qty, Text, Value

### Community 130 - "Collateral Model"
Cohesion: 0.25
Nodes (7): CollateralStatus, Held, Kept, Returned, KeyValuePairItem, Label, Status

### Community 132 - "Controls UI (3)"
Cohesion: 0.25
Nodes (8): Arrow, Check, Chevron, Igt, Placeholder, SortArrow, TextBlock, Path

### Community 133 - "Controls UI (4)"
Cohesion: 0.25
Nodes (8): BdScale, BoxScale, CheckScale, GripScale, IndicatorScale, RootScale, ThumbScale, ScaleTransform

### Community 134 - "Loan Details Panel UI (3)"
Cohesion: 0.25
Nodes (6): BtnCancelRemoveCollateral, BtnKept, BtnReminder, BtnReturned, BtnSaveCollateral, Button

### Community 135 - "Loan Details Panel UI (4)"
Cohesion: 0.25
Nodes (7): CollateralEditorCard, DetailsCard, InnerScrim, RemoveCollateralCard, StatusBadge, StatusPill, Border

### Community 136 - "Finance Managers"
Cohesion: 0.33
Nodes (3): Finance, LastErrors, BtnConfirmDelete

### Community 137 - "Finance Model (9)"
Cohesion: 0.29
Nodes (6): Info, Category, Color, Icon, Label, Type

### Community 138 - "Borrower View UI (3)"
Cohesion: 0.38
Nodes (6): CmbBalanceFilter, CmbBorrowerStatus, CmbSearchIn, CmbStatusFilter, TxtSearch, ComboBox

### Community 139 - "Settings View UI (3)"
Cohesion: 0.40
Nodes (6): Text, TxtBackupFolder, TxtCustomCurrency, TxtDataFolder, TxtSettingsFile, TextBox

### Community 140 - "Calc Catalog (4)"
Cohesion: 0.33
Nodes (6): AreaCalc, Description, Group, Icon, Id, Name

### Community 141 - "Calc Catalog (5)"
Cohesion: 0.33
Nodes (6): ElectricityCalc, Description, Group, Icon, Id, Name

### Community 142 - "Calc Catalog (6)"
Cohesion: 0.33
Nodes (6): HollowBlockCalc, Description, Group, Icon, Id, Name

### Community 143 - "Calc Catalog (7)"
Cohesion: 0.33
Nodes (6): PlasterCalc, Description, Group, Icon, Id, Name

### Community 144 - "Calc Catalog (8)"
Cohesion: 0.33
Nodes (6): SavingsPlanCalc, Description, Group, Icon, Id, Name

### Community 145 - "Calc Catalog (9)"
Cohesion: 0.33
Nodes (6): TileCalc, Description, Group, Icon, Id, Name

### Community 146 - "Expense Model (4)"
Cohesion: 0.33
Nodes (5): Info, Category, Color, Icon, Label

### Community 147 - "Report Calculator (4)"
Cohesion: 0.33
Nodes (6): StatusRow, Count, Label, Percent, Remaining, Status

### Community 148 - "Expenses View Code-behind (2)"
Cohesion: 0.33
Nodes (6): CategoryTotal, Amount, Color, Icon, Label, Percent

### Community 149 - "Controls UI (5)"
Cohesion: 0.40
Nodes (5): IsDropDownOpen, IsExpanded, HeaderToggle, ToggleBtn, ToggleButton

### Community 151 - "Expense Model (5)"
Cohesion: 0.40
Nodes (5): ExpenseStatus, DueSoon, Overdue, Paid, Upcoming

### Community 152 - "Finance Model (10)"
Cohesion: 0.40
Nodes (5): AccountType, Bank, Cash, EWallet, Other

### Community 153 - "Project Model (3)"
Cohesion: 0.40
Nodes (5): Info, Category, Color, Icon, Label

### Community 155 - "Accounts View UI (3)"
Cohesion: 0.60
Nodes (4): RbModeAdd, RbModeOut, RbModeTransfer, RadioButton

### Community 156 - "Calculators View Code-behind (4)"
Cohesion: 0.40
Nodes (3): BtnOpenProjects, ToolsNavigation, PendingProjectId

### Community 157 - "Calculators View UI (3)"
Cohesion: 0.40
Nodes (3): CmbProject, TxtNewProjectName, ComboBox

### Community 158 - "Expenses View UI (4)"
Cohesion: 0.50
Nodes (4): DpExpenseDue, DpExpensePaid, DpPayDate, DatePicker

### Community 159 - "Loan Details Panel UI (5)"
Cohesion: 0.60
Nodes (4): RbTabCollateral, RbTabPayments, RbTabSchedule, RadioButton

### Community 160 - "Settings View UI (4)"
Cohesion: 0.60
Nodes (4): PbConfirmPin, PbCurrentPin, PbNewPin, PasswordBox

### Community 161 - "Controls UI (6)"
Cohesion: 0.50
Nodes (4): Background, BorderBrush, BorderThickness, Bd

### Community 162 - "Controls UI (7)"
Cohesion: 0.50
Nodes (4): IsSubmenuOpen, Popup, Submenu, Popup

### Community 164 - "Controls UI (8)"
Cohesion: 0.50
Nodes (4): ContentSite, ExpandSite, Label, ContentPresenter

### Community 165 - "Controls UI (9)"
Cohesion: 0.50
Nodes (4): PART_LeftHeaderGripper, PART_RightHeaderGripper, Thumb, Thumb

### Community 166 - "Controls UI (10)"
Cohesion: 0.50
Nodes (4): PART_Track, Root, Grid, Track

### Community 167 - "Borrower View Code-behind (2)"
Cohesion: 0.50
Nodes (4): ValidationLevel, Error, Info, Warning

### Community 168 - "Calculators View UI (4)"
Cohesion: 0.67
Nodes (3): RbImperial, RbMetric, RadioButton

### Community 170 - "Settings View Code-behind (3)"
Cohesion: 0.50
Nodes (4): PinMode, Change, Remove, Set

### Community 171 - "Expenses View UI (5)"
Cohesion: 0.67
Nodes (3): BarPercent, Bar, ProgressBar

### Community 172 - "Controls UI (11)"
Cohesion: 0.67
Nodes (3): ArrowRotate, ChevronRotate, RotateTransform

### Community 173 - "Controls UI (12)"
Cohesion: 0.67
Nodes (3): ExpandShift, RootLift, TranslateTransform

### Community 174 - "Lend Report UI (3)"
Cohesion: 0.67
Nodes (3): Bar, Percent, ProgressBar

### Community 175 - "Lend Report UI (4)"
Cohesion: 0.67
Nodes (3): ListAttention, ListStatus, ItemsControl

### Community 176 - "Loans View UI (5)"
Cohesion: 0.67
Nodes (3): Icon, PriorityIcon, PackIcon

### Community 177 - "Personal Report UI (3)"
Cohesion: 0.67
Nodes (3): ListBills, ListGoals, ItemsControl

## Knowledge Gaps
- **1336 isolated node(s):** `net10.0-windows10.0.17763.0`, `MaterialDesignColors (5.3.2)`, `MaterialDesignThemes (5.3.2)`, `Microsoft.Toolkit.Uwp.Notifications (7.1.3)`, `Newtonsoft.Json (13.0.4)` (+1331 more)
  These have ≤1 connection - possible missing edges. (Counts symbols only; 1435 node(s) total have ≤1 connection when file, concept and rationale nodes are included.)
- **29 thin communities (<3 nodes) omitted from report** — run `graphify query` to explore isolated nodes.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `MainWindow` connect `Main Window Code-behind` to `Namespaces & Calc Catalog`, `Debts View Code-behind`, `Savings View Code-behind`, `Memorial View & Converters`, `Loans View Code-behind`, `Accounts View Code-behind`, `Settings View Code-behind`, `Projects View Code-behind`, `Deposits View Code-behind`, `PDF Exporter`, `Main Window Shell`, `Main Window Code-behind (4)`, `Expenses View Code-behind`, `Report Calculator`, `Borrower View Code-behind`, `Main Window Code-behind (2)`, `Income View Code-behind`, `Calculators View Code-behind`, `Theme Manager`, `Net Worth View Code-behind`, `Contact Developer View UI`, `Lend Report Code-behind`, `Main Window Code-behind (3)`, `Personal Report Code-behind`?**
  _High betweenness centrality (0.136) - this node is a cross-community bridge._
- **What connects `net10.0-windows10.0.17763.0`, `MaterialDesignColors (5.3.2)`, `MaterialDesignThemes (5.3.2)` to the rest of the system?**
  _1336 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Namespaces & Calc Catalog` be split into smaller, more focused modules?**
  _Cohesion score 0.05009578544061303 - nodes in this community are weakly interconnected._
- **Why does `CalculatorsView` connect `Calculators View Code-behind` to `Namespaces & Calc Catalog`, `Format Converters (2)`, `Calc Framework`, `Calculators View Code-behind (3)`, `Main Window Code-behind`, `Calculators View Code-behind (2)`, `Export Document`, `Calculators View UI (4)`, `Calculators View UI (2)`, `Ui Motion`, `Calc Catalog (2)`, `Calculators View UI`, `Format Converters`, `Projects View UI (4)`, `PDF Exporter`, `Calculators View Code-behind (4)`, `Calculators View UI (3)`?**
  _High betweenness centrality (0.087) - this node is a cross-community bridge._
- **Should `Expenses View UI` be split into smaller, more focused modules?**
  _Cohesion score 0.03341352579524191 - nodes in this community are weakly interconnected._
- **Why does `Loan` connect `Loan Model` to `Namespaces & Calc Catalog`, `JSON Data Reader`, `Finance Calculators (4)`, `Loans View Code-behind`, `Deposit Manager (2)`, `Collateral Manager`, `Deposits View Code-behind`, `Borrower Manager`, `Deposit Manager`, `Report Calculator`, `Export Document`, `Loan Details Panel Code-behind (2)`, `Loan Schedule`, `Loan Manager`, `Loan Details Panel Code-behind`, `Finance Calculators (2)`, `Borrower Model`, `Report Calculator (2)`, `Reminder Card UI`?**
  _High betweenness centrality (0.075) - this node is a cross-community bridge._
- **Should `Savings View UI` be split into smaller, more focused modules?**
  _Cohesion score 0.03283173734610123 - nodes in this community are weakly interconnected._