# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Solution layout

`CoinTrace.slnx` (new Visual Studio XML solution format) contains three projects:

- **CoinTrace.WPF** – the real app ("Coin Trace", personal finance + lending tracker). .NET 10, WPF, `net10.0-windows10.0.17763.0`, nullable + implicit usings on. Packages: MaterialDesignThemes, Newtonsoft.Json, PDFsharp, Microsoft.Toolkit.Uwp.Notifications (toasts).
- **CoinTrace.WF** – small WinForms stub (`Form1`, `View/Borrower`). Not the active app; don't add features here.
- **CoinTrace.Setup** – `.vdproj` MSI installer (Visual Studio Installer Projects extension). Only buildable from Visual Studio, not `dotnet`.

There are no test projects and no lint config. If a build fails with a "file is locked" error copying `CoinTrace.WPF.exe`, the app is still running — close it first.

## Commands

```
dotnet build CoinTrace.WPF/CoinTrace.WPF.csproj
dotnet run --project CoinTrace.WPF/CoinTrace.WPF.csproj
```

Build the `.csproj` directly rather than the `.slnx` (the installer project can't be built by the CLI).

## Standing rule
**Never delete or remove the Memorial view (`CoinTrace.WPF/View/MemorialView`) and keep it as it is** (Alan's one personal condition for the project; he changes it himself). The app is free and open source; credits to the NuGet packages must be kept.

## Pending: public release review
`PUBLIC_RELEASE_TODO.md` (repo root, written 2026-11-19 from the Smart Tools notes, this project NOT audited yet) lists signing, licenses/privacy, install tests, data-safety and shared-code items to fix in a later session. Read it first when Alan asks about releasing or hardening the app.

## Architecture (CoinTrace.WPF)

No MVVM framework or DI container. Views are code-behind UserControls in `View/`; `MainWindow` owns one instance of each view and swaps them with `NavigateTo(view)`. The shell is the Smart Tools one (custom `WindowChrome` title bar, floating sidebar, header card with Back button + icon badge + breadcrumb, `HomeView` with search, icon-only sidebar under 760 px). The sidebar sections and Home tiles are built from `Controllers/PageCatalog.cs` (id = old button name, which is also the saved `LastPage`). Adding a screen means a new view, a `PageInfo` line in `PageCatalog`, an entry in `MainWindow.RegisterPages`, and name/description strings in both language files.

**`Controllers/` is a misnomer-prone folder: namespaces do not match the folder.** Files there declare `CoinTrace.WPF.Services` (managers, calculators, stores), `CoinTrace.WPF.Models` (model classes), or `CoinTrace.WPF.View` (value converters and chart controls, so XAML can reach them via `local:`). `ControllersNamespace.cs` exists only to keep `using CoinTrace.WPF.Controllers;` valid. Find types by name, not by namespace.

**`Models/` folder (started with Borrower).** `Models/BorrowerModel.cs`, `Models/LoanModel.cs` and `Models/DepositModel.cs` and `Models/IncomeModel.cs` and `Models/ExpenseModel.cs` and `Models/SavingsModel.cs` and `Models/AccountModel.cs` hold `Borrower`/`Loan`/`Deposit`/`Income`/`Expense`/`SavingsGoal`/`Account`+`AccountTransfer` (and `Models/DebtModel.cs` for `Debt`+`DebtEntry`) (+ enums, Find/summary records, `LoanError`); the rest of the models are still in `Controllers/*Model.cs`. Namespace stays `CoinTrace.WPF.Models`, so moving a model needs no `using` changes. UI/structure rules (Smart Tools style) are in `CoinTrace.WPF/Themes/ui-style-guide.md`; the Borrower page is the reference. Code-behind strings use `Loc.Get(...)` (`Modules/Loc.cs`).

### Data layer
- Each domain (Borrowers, Loans, Collateral, Deposits, Expenses, Savings, Income, Accounts, Debts, Budget, Projects…) has a `*Manager` singleton (`Manager.Instance`) holding `ObservableCollection`s that views bind to. Models live in `*Model.cs` files (`FinanceModel.cs`/`FinanceManagers.cs` hold the newer income/accounts/debts/budget group).
- Persistence is JSON files in `%AppData%\CoinTrace\` (`DataPaths.File(name)`), shaped `{ "NextId": n, "<ListName>": [...] }`.
- `JsonDataFile` is a deliberately **forgiving reader**: records are read as raw `JObject` and built field-by-field with tolerant getters (`Str/Dec/Int/Date`) that accept multiple alias names per field and never throw (supports older/hand-edited files). A non-JSON file is copied to a timestamped backup before erroring, so a save can't destroy it. Preserve this tolerance when adding fields — add aliases rather than breaking old files.
- `JsonListStore<T>` is the shared load/save/rollback plumbing for newer managers: IDs repaired if missing/duplicate, deleted IDs never reused, saves immediately on every change, memory rolled back if the save fails. Older managers (Borrower, Loan, Deposit, Expense, Savings) implement the same rules by hand.
- `BackupService` zips the data files. Its `DataFiles` array is a **whitelist** used for both backup and restore: a new data file must be added there or it won't be backed up/restored. Settings (`AppSettingsStore`, `settings.json`) are intentionally excluded from restore.
- `AppSettingsStore` is a static, lazily loaded settings object; it must never throw (bad file â†’ defaults).

### Calculators
`CalcFramework.cs` defines `Calculator` and the `Qty` unit system: calculators work in **metric internally**, and `Units` converts for display/input per Settings > Units. To add a calculator, write a class in `CalcCatalog.cs` and list it in `CalcCatalog.All`. Each `CalcGroup` (Home & Construction, Loans & Money, Vehicles, Household) is its own sidebar page: `MainWindow` creates one `CalculatorsView(group)` per group, which lists only that group's calculators, so a new calculator just needs the right `Group`. `FinanceCalculators.cs` / `LoanSchedule.cs` hold the loan/interest math.

### Look (soft glass / depth, restyled 2026-11-20)
Surfaces, shadows, radii and the rule "no Effect on cards that hold a DataGrid/TextBox" are in `CoinTrace.WPF/Themes/ui-style-guide.md` (section "Look"). Page roots must stay `Transparent` so the `WindowBackdrop` in `MainWindow` shows through. To check styles without launching the app (it writes to `%AppData%\CoinTrace` on start), use a scratch WPF project that references `CoinTrace.WPF.csproj`, merges `Themes/Light|Dark.xaml`, `Themes/Controls.xaml`, `View/DialogStyles.xaml`, renders sample controls and saves a PNG. Use `dotnet build --no-incremental` after such a harness build (shared obj folder).

### Theming and localization (runtime swapping)
- `Modules/ThemeManager` swaps `Themes/Light.xaml` / `Dark.xaml` merged dictionaries at runtime; `Themes/Controls.xaml` and `View/DialogStyles.xaml` hold shared styles.
- `Modules/LanguageManager` swaps `Language/en.xaml` / `es.xaml`. UI text must use `{DynamicResource Str_...}`, and **`en.xaml` and `es.xaml` must keep the exact same `x:Key` set**. To add a language: add it to `LanguageManager.Supported` plus a matching xaml file.
- The language is applied in `App.OnStartup`, before `MainWindow` (and the pages it creates as fields) is constructed. Code-behind text must come from `Loc.Get/Format` when it is **used** (e.g. in `Refresh()`), not be cached in a constructor, or it falls back to the raw `Str_` key and ignores later language switches. `MainWindow` bumps its format version on `LanguageChanged` so pages rebuild code-set text when shown again.
- Calculator text lives in the language files too (`Str_Calc_*`): `CalcInput` label/hint/choices hold keys and resolve lazily; names, results and tips use `Loc.Get/Format`. The same goes for text built in services (`LoanSchedule` reminders/plan text, `LoanDocuments`, `ProjectQuote`, `ExportHelper`, `PdfExporter`).
- Language dictionaries are identified by filename (`{code}.xaml`), so don't give theme files language-code names.

### Misc notes
- `PROJECT_DOCUMENTATION.md` (repo root) is a longer human-oriented walkthrough; read it for per-screen detail instead of duplicating it here.
- `CoinTrace.WPF/graphify-out/` is a generated knowledge graph (`GRAPH_REPORT.md`); `/graphify` queries it. It is not source.

### Other services
`PdfExporter`/`ExportDocument`/`ExportHelper` (PDFsharp exports), `ReportCalculator` + `LendReport`/`PersonalReport` views, `PinService` (app lock), `ToastNotificationManager`, `PhotoHelper`.

### Where we left off (2026-11-20)
Built OK, uncommitted, checked with an offscreen harness on the real `MainWindow` (never shown; data folder hash unchanged), NOT clicked through in the live app. Done this session: soft glass restyle of the whole app (shared styles, shell, Home), in-app modals (`AppModal`/`AppDialog`, CSV import), rounded DataGrid corners, taller grid header, Memorial rounded background, **Glass theme + see-through window** (`Themes/Glass.xaml`, `Themes/GlassWindow.cs`; Smart Tools has the same), Ctrl+K palette, Home "Coming up" / pinned / recent, remembered sort, saved-file modal, Undo for Borrowers / Loans / Savings / Debts / Accounts (the undo code paths themselves were compiled but NOT run: they write real data). Details and rules in `CoinTrace.WPF/Themes/ui-style-guide.md`. Not done: per-page layout restructure (pages got the new look through shared styles only), Mica for non-Glass themes, checking Glass contrast on every page in the real app, Windows 10 acrylic path.

### Where we left off (2026-12-20, options always on screen)
Built OK, uncommitted. Eight list pages rendered offscreen (Dark en 1400 px, Light es 1000 px) with the real data (data folder checksum unchanged); NOT clicked in the live app. Alan asked for options that are always available instead of collapsible cards. The foldable Find sidebar is gone from Borrowers, Loans, Deposits, Expenses, Income, Savings, Accounts and Debts: search + filters are an always-visible filter bar above the list (styles `FilterBarCard`, `FilterSearchBox`, `FilterSearchIcon`, `FilterField`, `FilterLabel`, `FilterComboBox` at the end of `Themes/Controls.xaml`; rules in the style guide, "Layout"). Control names and handlers did not change. Expenses, Income and Debts keep their non-filter cards in a fixed right column `InsightsPanel`. Removed: `BtnToggleFind` and its handlers, `SidebarToggleButtonStyle`, MainWindow's Remember/RestoreFindSidebar, `AppSettingsStore.IsFindSidebarHidden/SetFindSidebarHidden` + `HiddenFindSidebars` (old settings files still load), 16 `Str_*_FindTitle/ToggleTip` keys. Also translated 11 `Str_Common_*` strings that were English in `es.xaml` (Buscar, Editar, Exportar...). Not changed: the app navigation's foldable sections; the calculators/Net worth/Projects/Settings left panels (they are lists, not options). Seen: at a page height of about 760 px the wrapped filter bar leaves the Accounts list short enough that its empty-state badge overlaps the column headers. Not checked: Glass, Ctrl+F in the app, a filter with a custom date range open.
