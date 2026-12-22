# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## State (2026-12-21): Smart Tools main window + password lock + Settings
All app code was removed on branch `UI-Redesign` and the app is rebuilt from Alan's instructions. What exists now in `CoinTrace.WPF`:
- `MainWindow` copied from Smart Tools: custom title bar (`WindowChrome`, 52 px): brand, Home toggle, icon + page name, search field (Ctrl+K focuses it; for now it only reacts to the word "toxy"), theme button (Light/Dark, saved in `%AppData%\CoinTrace\shell.json`), minimize/maximize/close; empty page area `MainContentArea`; modal layer `ModalHost` (Esc or a click outside closes). Starts maximized.
- `Themes\Light.xaml` and `Dark.xaml` are Smart Tools' files, unchanged (same token names: `ContentBg`, `CardBg`, `CardBorder`, `RowBg`, `AccentColor`, `AccentFill`, `ScrimBg`...). `Language\en.xaml` and `es.xaml` hold only the title bar and memorial strings. `Modules\ThemeManager` swaps the theme and language dictionaries (language follows Windows).
- `View\MemorialView` is Smart Tools' memorial card (arch photo, beating heart, drifting hearts, floral background), shown in the modal layer.
- `Themes\Controls.xaml` is Smart Tools' shared style file (plus its helpers in `Controls\`: `ChoiceIcon`, `PresetChips`, `RoundCorners`, `UpperCaseConverter`; `Modules\ModalState`). Use its styles (`CardStyle`, `CardHeader`, `FieldLabel`, `AccentPrimaryButtonStyle`, `DangerButtonStyle`...) for every page.
- **Password lock** (`Modules\AppLock`, file `%AppData%\CoinTrace\lock.json`): only a random salt + PBKDF2-SHA512 hash (600,000 rounds) is stored, never the password; passwords are char[] wiped after use. Locks at start (when a password is set), after N idle minutes (0/1/2/5/10/15/30/60, default 5; mouse/keyboard resets it), on minimize, on Windows lock/sign-out (both can be turned off). `View\LockView` covers the page area (title bar stays); `View\PasswordDialogView` is the card for set/change/remove, shown with `MainWindow.ShowModalCard`. A damaged lock.json is moved to `lock.json.bad` and the app starts without a password. It stops someone at the open app; it does NOT encrypt files on disk (no data exists yet: when it does, derive an encryption key from the password). Tested in a scratch console against a temp file (22 checks incl. idle timer by reflection); the real window flow (typing the password, the timer firing, minimize, Windows lock) was NOT driven by hand.
- `View\SettingsView`: Smart Tools layout (section list left, cards right), one section "Security" (password card + locking card). Title bar: Settings cog, lock-now button (only with a password).
- **Deposits page** (payments received on a loan; `deposits.json`, `Modules\DepositStore`): a loan's paid amount = its own `Paid` (paid before deposits) + its deposits (`Loan.TotalPaid`, filled by `LoanStore`). A deposit cannot exceed what the loan owes, nor be dated before the loan start or in the future; its loan cannot change; a loan with deposits cannot be deleted. **Settings > Borrower score** (`Modules\ScoreSettings`, `scoring.json`): punctuality/amount weight (default 60/40) and the "behind" tolerance (default 10%).
- **Lent reminders** (`Modules\LoanReminders` + pure `LoanReminderPlanner`, settings and "already reminded" memory in `loanreminders.json`; Settings > General > Lent reminders): toast when a payment is due within N days (0-14) or overdue (repeat every 1-14 days or once); paid in full = the finish date, instalments = the first unpaid instalment; says when it was only partly paid. Checks 15 s after start and every 30 min (`App.OnStartup`). Needs the master Reminders switch on.
- **Expenses page** (`expenses.json`, `Modules\ExpenseStore`, `Models\Expense`): category (free text with suggestions), amount, due date, repeat (once/weekly/monthly/yearly), status (stored Pending/Paid; "Overdue" is derived from the due date), notes. One-click mark as paid (row button, toolbar, Ctrl+P): a repeating expense gets its next one created once (`Renewed`, `AnchorDay` keeps day 31 across short months). Month filter (default: this month) drives the summary card. Category is the link the Budgets page will use (not built yet).
- **Borrowers and Lent pages** (CRUD with a filterable DataGrid and a summary card each; data in `borrowers.json` and `loans.json`, both in the backup whitelist). `Modules\BorrowerStore` and `Modules\LoanStore` refuse every change if their file cannot be read (never overwrite). `Modules\LoanAnalysis` gives each borrower a score 0-100 (60% punctuality, 40% amount paid vs. expected by today) and an attention level; the Borrowers "Records" column shows it and the auto note is added to the Notes column (not stored). Loan interest is a % of the amount for the whole loan. A borrower with loans cannot be deleted; a Blocked borrower gets no new loans. **Damaged data file fallback** (`BackupService.RecoverDataFile`, used by the three stores): an unparseable `borrowers/loans/deposits.json` is moved aside as `name.json.bad-<time>` (never deleted), the newest backup with a good copy of that one file is put back, else a new empty list starts; the page shows a notice. A file that is only locked, or that cannot be moved, is left alone with `LoadError` (changes refused). Currency in use cannot be removed (Settings). Logic tested in a scratch console on a temp folder; the screens were only opened (empty), never filled with data, to keep the real `%AppData%\CoinTrace` untouched.
**Alan directs the rebuild step by step. Build only what he asks, in the way he asks; do not design or add pages, features, architecture or packages on your own.** Propose ideas, but wait for his go-ahead.
The old app is in git: commit `1999ebe` is the last full version. Read it only when Alan asks to bring something back.

## Standing rule
**Never delete or remove the Memorial view (`CoinTrace.WPF/View/MemorialView`) and keep it as it is** (Alan's one personal condition for the project; he changes it himself). Its colours are fixed on purpose (a photo stage); its texts are the `Str_Memorial_*` keys in the language files. The app is free and open source; credits to the NuGet packages must be kept.

## Solution layout
`CoinTrace.slnx`: **CoinTrace.WPF** (the app, .NET 10 WPF, `net10.0-windows10.0.19041.0`, needs Windows 10 2004 or newer for the toasts; uses the `Microsoft.Toolkit.Uwp.Notifications` package for Windows notifications), **CoinTrace.WF** (old WinForms stub, not used), **CoinTrace.Setup** (`.vdproj` installer, Visual Studio only).

## Commands
```
dotnet build CoinTrace.WPF/CoinTrace.WPF.csproj
dotnet run --project CoinTrace.WPF/CoinTrace.WPF.csproj
```
Build the `.csproj`, not the `.slnx` (the installer project can't be built by the CLI). A "file is locked" error means the app is still running.

## Data
Alan's real data from the old app is in `%AppData%\CoinTrace` (JSON files, Backups). Never change or delete anything there without asking. A `CoinTrace.db` file there (36 KB, created 2026-12-20 22:59) came from a short-lived rewrite that was then removed; it is not used by anything now.

## Pending
`PUBLIC_RELEASE_TODO.md` (repo root) lists release items (signing, licenses/privacy, install tests, data safety) written for the old app; re-check it against the new one before a release.
