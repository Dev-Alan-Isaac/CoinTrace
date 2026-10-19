# Coin Trace (WPF) – Project Documentation

Coin Trace is a Windows desktop app for tracking **money you lend** and **your own personal finances**. This document describes the WPF project (`CoinTrace.WPF`), how it is organised and how to extend it.

- **Stack:** .NET 10, WPF (`net10.0-windows10.0.17763.0`), C# with nullable and implicit usings on
- **Packages:** MaterialDesignThemes / MaterialDesignColors 5.3.2 (icons, base styling), Newtonsoft.Json 13 (storage), PDFsharp 6.2 (PDF export), Microsoft.Toolkit.Uwp.Notifications 7.1 (toasts)
- **Storage:** JSON files in `%AppData%\CoinTrace\` (no database, no server)
- **Languages:** English and Spanish, switchable at runtime
- **Themes:** Light, Dark or follow Windows, switchable at runtime

---

## 1. Solution layout

| Project | Purpose |
|---|---|
| `CoinTrace.WPF` | The real application (this document). |
| `CoinTrace.WF` | Small WinForms stub (`Form1`, `View/Borrower`). Not the active app. |
| `CoinTrace.Setup` | `.vdproj` MSI installer. Builds only from Visual Studio (Installer Projects extension). |

There are no test projects. Build and run the `.csproj` directly, not the `.slnx`:

```
dotnet build CoinTrace.WPF/CoinTrace.WPF.csproj
dotnet run   --project CoinTrace.WPF/CoinTrace.WPF.csproj
```

> If the build fails with a "file is locked" error while copying `CoinTrace.WPF.exe`, the app is still running. Close it and build again.

---

## 2. Folder structure (`CoinTrace.WPF`)

```
App.xaml / App.xaml.cs        Application entry, merges theme + language dictionaries
MainWindow.xaml(.cs)          Shell: sidebar navigation, breadcrumb, lock screen
Controllers/                  Managers, models, calculators, exporters (see note below)
Modules/                      ThemeManager, LanguageManager, ToastNotificationManager
Themes/                       Light.xaml, Dark.xaml, Controls.xaml (shared styles)
Language/                     en.xaml, es.xaml (UI strings)
View/                         One UserControl per page, plus dialogs/panels
Images/                       App icon, Memorial images
```

**Important – namespaces do not match folders.** Files in `Controllers/` declare one of:

| Namespace | What lives there |
|---|---|
| `CoinTrace.WPF.Services` | Managers, stores, calculators, exporters |
| `CoinTrace.WPF.Models` | Model classes and enums (`*Model.cs`) |
| `CoinTrace.WPF.View` | Value converters and chart controls (so XAML can use them through `local:`) |

`ControllersNamespace.cs` exists only so `using CoinTrace.WPF.Controllers;` stays valid. Find types by name, not by namespace.

---

## 3. Application shell (`MainWindow`)

There is no MVVM framework and no dependency-injection container. `MainWindow` owns **one instance of every page** and swaps them with `NavigateTo(view, label)`.

The left navigation is grouped:

| Group | Pages |
|---|---|
| **Lending** | Borrowers, Loans, Deposits, Lending Report |
| **Personal** | Income, Expenses, Savings, Accounts, Debts, Net Worth, Reports |
| **Tools** | Home & Construction, Loans & Money, Vehicles and Household calculators (one page each), Project Estimator |
| **Options** | Settings |

Other shell features:

- Breadcrumb showing the active page, plus **Contact Developer**, **Theme toggle** and **Lock** buttons in the top bar.
- **PIN lock:** `Ctrl+L` locks the window when a PIN is set. The window starts locked so no data flashes before the PIN is entered.
- The last page opened is remembered (`AppSettingsStore.LastPage`).
- Calculators and Project Estimator link to each other through `ToolsNavigation`.

**Adding a page:** create the view in `View/`, add a field for it plus a sidebar button and click handler in `MainWindow`, and add its strings to both language files.

---

## 4. Data layer

### 4.1 Managers

Each domain has a manager that holds `ObservableCollection`s the views bind to. Most are singletons (`Manager.Instance`).

| Manager | Data | File(s) |
|---|---|---|
| `BorrowerManager` | Borrowers | `borrowers.json` |
| `LoanManager` | Loans | `loans.json` |
| `DepositManager` | Payments received on loans | `deposits.json` |
| `CollateralManager` | Items held as security (+ photos) | `collateral.json`, `Photos/` |
| `ExpenseManager` | Expenses | `expenses.json` |
| `SavingsManager` | Savings goals and entries | `savings.json`, `savings-entries.json` |
| `IncomeManager` | Income | `incomes.json` |
| `AccountManager` | Accounts and transfers | accounts + transfers files |
| `BudgetManager` | Budgets | `budgets.json` |
| `DebtManager` | Debts you owe and their entries | debts file, `debt-entries.json` |
| `NetWorthHistory` | Net-worth snapshots | `networth-history.json` |
| `ProjectManager` | Project estimates | `projects.json` |

Files live in `DataPaths.Folder` (`%AppData%\CoinTrace`).

### 4.2 File format and forgiving reader

Files are saved as:

```json
{ "NextId": 5, "Borrowers": [ { ... }, { ... } ] }
```

`JsonDataFile` is a deliberately **forgiving reader**:

1. `ReadRecords` parses the file into raw `JObject` records without forcing a C# type.
2. Each manager builds objects field by field with tolerant getters (`Str`, `Dec`, `Int`, `Date`) that accept several alias names per field and never throw. This supports older and hand-edited files (bare `[...]` lists, text/GUID IDs, other field names).
3. If a file is not JSON at all, it is **copied to a timestamped backup before the error is reported**, so the next save cannot destroy the original.

> When adding a field, add aliases instead of renaming, so old files keep loading.

### 4.3 `JsonListStore<T>`

Shared load/save/rollback plumbing used by the newer managers (income, accounts, debts…). Rules:

- IDs are repaired if missing or duplicated; a deleted ID is never reused.
- Every change is saved immediately.
- If saving fails, the in-memory change is rolled back.

The older managers (Borrower, Loan, Deposit, Expense, Savings) follow the same rules by hand.

### 4.4 Core relationships

```
Borrower 1 ──< Loan 1 ──< Deposit (payments)
                    └──< Collateral item
Deposit ──> Account (optional: money received into an account)
Loan    ──> Account (optional: money lent from an account)
```

- A **Deposit** is the single way a payment reaches a loan. `DepositManager.Add/Update/Delete` also updates the loan's `AmountPaid`, `LastPaymentDate` and status, and saves both files (`SaveBoth`), rolling both back if either save fails.
- Deleting a loan goes through `DeleteLoanWithDeposits` so its deposits and collateral go with it.
- Validation lives in `DepositManager.Validate`: amount > 0, not more than what is left, date not in the future and not before the loan started, note ≤ 500 characters.

### 4.5 Settings and backups

- **`AppSettingsStore`** – static, lazily loaded settings in `settings.json`: theme, last page, currency symbol, date format, unit system, auto-backup options, PIN hash/salt/iterations and auto-lock minutes. It must never throw: a missing or corrupt file means defaults.
- **`BackupService`** – zip backups of the data files.
  - *Back up now* (kept), *Automatic daily* (only the newest N kept), *Before restore* (safety copy, kept).
  - `BackupService.DataFiles` is a **whitelist** used for backup *and* restore. **A new data file must be added there or it will not be backed up or restored.**
  - Collateral photos are stored in the zip under `Photos/`.
  - Settings (theme, PIN, backup folder) are intentionally **not** restored, so an old backup cannot lock you out with an old PIN.
- **`PinService`** – optional privacy lock (4–8 digits, PBKDF2-hashed). After 5 wrong attempts there is a 30-second wait that doubles up to 5 minutes. It locks the window; it does **not** encrypt the data files.

---

## 5. Lending logic

### 5.1 Loans

Loans use **flat interest** on the amount borrowed. Key fields: borrower, principal, interest %, start date, end date, priority (`High/Medium/Low`), payment plan (one payment, or instalments with a `PaymentFrequency`), late fee and grace days, optional "lent from account", notes. Statuses: `Unpaid`, `Partial`, `Paid`, `Overdue`.

### 5.2 `LoanSchedule`

Pure calculations (no files, no WPF) that derive the schedule from a loan and its deposits:

- The total due is split into equal instalments (the last takes the rounding difference); the first is due on `FirstDueDate`, then one every frequency step. No plan means a single payment due on the end date.
- Payments fill the **oldest unpaid instalment first**; extra rolls into the next. Money counted as paid before deposits were tracked is treated as paid on the start date.
- **Late fee:** if an instalment is still unpaid after its grace days, the fee is added once and must be paid like the rest of that instalment.
- **Reliability** (`ReliabilityRating`): every instalment that has fallen due counts; "on time" means fully paid within the tolerance of its due date. Shown as the *Record* column on Borrowers.

`DepositManager.RefreshSchedules()` recomputes this for all loans; pages call `RefreshIfDayChanged()` on load so statuses and fees are correct after midnight.

### 5.3 Borrowers

Name, address, contact, notes and status (`Active`, `Overdue`, `Settled`, `Inactive`). `LoanCount`, `Balance` and `Reliability` are kept up to date by `LoanManager`.

### 5.4 Documents

`LoanDocuments` builds the **borrower statement** and the **payment receipt**. A **payment reminder** message is generated from the borrower's most urgent loan (late first, otherwise the next due).

---

## 6. Personal finance

| Area | Notes |
|---|---|
| Income | Category, source, amount, optional account |
| Expenses | Category, repeat, status |
| Savings | Goal types, status, entries (deposits/withdrawals) |
| Accounts | Account types, balances derived from movements, transfers |
| Debts | `DebtKind`, entries; `DebtPlanner` compares payoff plans |
| Budgets | `BudgetManager` + `BudgetCalculator` (`BudgetLevel`) |
| Net Worth | `NetWorthCalculator` + `NetWorthHistory` snapshots |
| Reports | `ReportCalculator`: lending report and personal report |

`FinanceLedger` (in `FinanceCalculators.cs`) builds account movements from the different sources (`LedgerSources`) so balances are derived, not stored twice.

### Calculators

`CalcFramework.cs` defines `Calculator` and the **`Qty`** unit system. Calculators work in **metric internally**; `Units` converts input and output according to Settings → Units. `CalcCatalog.All` lists every calculator, grouped (Home & construction, Loans & money, Vehicles, Household…).

**Adding a calculator:** write a class in `CalcCatalog.cs` and add it to `CalcCatalog.All`.

### Project Estimator

`ProjectManager` stores cost estimates (`projects.json`) and exports them as documents.

---

## 7. Export

- `ExportHelper.ShowMenu(button, buildFunc)` is the shared **Export** button: a small menu (Spreadsheet CSV / Printable PDF), a save dialog, then an offer to open the file.
- Pages only supply a function that builds an `ExportDocument` from **what is on screen right now** (same filter, same sort), so the export matches the view.
- `ExportDocument` holds sections, typed columns (`ExportKind`) and optional totals. `CsvExporter` and `PdfExporter` (PDFsharp) render it.

---

## 8. Theming and localisation

### Themes

- `ThemeManager` swaps `Themes/Light.xaml` / `Dark.xaml` (or follows Windows) at runtime.
- **Light.xaml and Dark.xaml must define exactly the same keys.**
- `Themes/Controls.xaml` holds every shared style; `View/DialogStyles.xaml` holds dialog styles.
- Key brushes: `ContentBg`, `CardBg`, `CardBorder`, `RowBg`, `TextPrimary`, `TextSecondary`, `InputBg/InputBorder/InputText`, `AccentColor`, `AccentFill` (accent surfaces with white text), `AccentColorSubtle`, `AccentGradient`, `Status{Success,Info,Warning,Error}{Bg,Fg}`, `Sidebar*` (including `SidebarBg`, `SidebarCardBg`, `SidebarText`, `SidebarTextMuted`).

### Languages

- `LanguageManager.Apply(code)` swaps `Language/en.xaml` / `es.xaml`.
- UI text should use `{DynamicResource Str_...}`.
- **`en.xaml` and `es.xaml` must keep the exact same `x:Key` set.**
- To add a language: add it to `LanguageManager.Supported` and create a matching `{code}.xaml`.
- Language dictionaries are recognised by file name (`{code}.xaml`), so never give a theme file a language-code name.

---

## 9. UI conventions

The pages follow the same visual language as the Smart Tools app.

- **Only theme tokens in views** (`{DynamicResource ...}`); no hex colours except the dark scrim behind dialogs. White is fine only on accent/gradient fills.
- **Accent surfaces with white text use `AccentFill`**; `AccentColor` is for text, borders and indicators.
- **No `Effect` on elements that contain text** (it blurs the text).
- **List pages (Borrowers, Loans)** share one structure, top to bottom:
  1. **Actions card** – primary button (Register / New Loan), a hint line, Export.
  2. **Find card** – search plus filter dropdowns and a Clear button.
  3. **List card** – `CardHeader` with the count, then the `DataGrid`.
  - Loans also shows a **summary footer** under the list that follows the active filter.
- **Right-click row menu** on Borrowers (Edit, Remove, Change status, Statement, Reminder) and Loans (Record payment, Details, Edit, Remove). Right-click selects the row first.
- **Dialogs** are overlays inside the page sharing one scrim: click outside or press `Esc` to close, `Enter` confirms (except in notes boxes, open dropdowns and date boxes). The New/Edit loan dialog is split into sectioned cards with a pinned footer.
- **Status chips** use the `Status*` token pairs; empty states use `EmptyStateBadge`.
- Reusable building blocks in `Controls.xaml`: `CardStyle`, `SidebarGroupHeader`, `CardHeader`, `EmptyStateBadge`, `InputBarStyle`, `ModeToggleButtonStyle`, `StatusPillStyle`, `PrimaryButtonStyle`, `AccentPrimaryButtonStyle`, `DangerButtonStyle`, plus Coin Trace's own `Secondary/Success/Warning/Info` button variants (and `Accent*` versions) at the end of the file.

### Pages at a glance

| Page | File | Notes |
|---|---|---|
| Borrowers | `BorrowerView` | Find by name/ID/address/contact/notes, status, balance; row menu; statement and reminder |
| Loans | `LoansView` + `LoanDetailsPanel` | New/Edit dialog, **Record payment** dialog, details (schedule, payments, collateral, reminder, statement), summary footer |
| Deposits | `DepositsView` | All payments; add/edit/remove; receipts |
| Lending Report | `LendReport` | Lending analytics |
| Income / Expenses / Savings / Accounts / Debts / Net Worth | matching `*View` | Personal finance |
| Personal Report | `PersonalReport` | Personal analytics |
| Calculators / Project Estimator | `CalculatorsView`, `ProjectsView` | |
| Settings | `SettingsView` | Theme, language, currency, date format, units, backups, PIN |
| Contact Developer / Memorial | `ContactDeveloperView`, `MemorialView` | |

---

## 10. Common tasks

| Task | Where |
|---|---|
| Add a data file | Create a manager (preferably on `JsonListStore<T>`), use `DataPaths.File(name)`, **add the name to `BackupService.DataFiles`** |
| Add a field to a model | Add the property, read it with tolerant getters (with aliases), include it in `CopyDetailsFrom` |
| Add a string | Add the same `x:Key` to both `en.xaml` and `es.xaml` |
| Add a theme colour | Add the same key to both `Light.xaml` and `Dark.xaml` |
| Add a calculator | Class in `CalcCatalog.cs` and an entry in `CalcCatalog.All` |
| Record a payment from code | `DepositManager.Instance.Add(new Deposit { LoanId, Amount, Date, Note, AccountId })` – never edit `AmountPaid` directly |
| Make a page exportable | `ExportHelper.ShowMenu(button, BuildExport)` with a function that builds an `ExportDocument` from the visible rows |
