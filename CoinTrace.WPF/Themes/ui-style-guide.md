# CoinTrace â€“ UI & structure guide

Adapted from Smart Tools (`Smart-Finder/Smart Tools.WPF/Themes/ui-style-guide.md`). The Borrower page is the reference implementation; bring other pages up to this standard as they are touched.

## Structure (per feature)
- `Models/<X>Model.cs` â€“ plain data only: enums, records, INotifyPropertyChanged items. No WPF types, no I/O. Namespace `CoinTrace.WPF.Models`. Started with Borrower; other models still live in `Controllers/*Model.cs` and move over one at a time.
- `Controllers/<X>Manager.cs` â€“ all logic: load/save, rules, filtering (`Matches`), summaries (`Summarize`), export documents. No WPF controls. Namespace `CoinTrace.WPF.Services`.
- `View/<X>View.xaml(.cs)` â€“ UI only: read controls, call the manager, render. Keep `x:Name` and handler names stable.

## Layout
- Content margin `16,8,16,16`. Actions card on top, list card below, options sidebar (280 px, `SidebarPanelStyle` > `SidebarGroupCardStyle` > `SidebarGroupHeader`) on the right, toggled by the `TuneVariant` button.
- Content cards = `CardStyle` + `CardHeader`. Empty state = `EmptyStateBadge` + bold line + muted hint + action (different text for "no data" and "no match").

## Strings
- Every user-facing string is `Str_<Area>_<Name>` in BOTH `Language/en.xaml` and `Language/es.xaml` (same key set; check with a key diff).
- XAML: `{DynamicResource Str_...}`. Code-behind: `Loc.Get(key)` / `Loc.Format(key, args)` (`Modules/Loc.cs`); the Borrower view wraps it as `T("Name")`.
- Enums shown to the user get one key per value (`Str_Borrower_Status_Active`) and a small text converter; never show `enum.ToString()`.
- Managers return codes (`BorrowerNameError`) not English text; the view translates them. Exception messages thrown by managers are developer-facing only.

## Colour and theme
- Only `{DynamicResource}` tokens in views. Set colours from code with `SetResourceReference` (never hex, never `TryFindResource`) so they follow Light/Dark switches. Overlay scrims use `Background="{DynamicResource GlassScrim}"` (theme-tinted translucent veil) plus `GlassBackdrop.Show/Hide(OverlayScrim)` from `ShowOverlay`/`CloseOverlay`, which blurs every sibling declared *before* the scrim (page content) and leaves the dialogs after it sharp. Scrim and dialog cards need `Grid.RowSpan` over all root rows or they centre in the top row only.
- Status colours: `Status{Success,Info,Warning,Error}{Bg,Fg}`; chips/badges colour themselves with DataTriggers on the enum, not in the model.

## Controls and input
- Filter/option ComboBoxItems carry a `Tag` (enum name); code reads the Tag, never `SelectedIndex`.
- Handlers that can fire during `InitializeComponent` start with `if (!_viewConstructed) return;`.
- Destructive actions confirm, default focus on Cancel, and say why when blocked (e.g. a borrower with loans cannot be removed).

## Motion (`Themes/UiMotion.cs`)
- `Pop` when a count/badge value changes, `FadeIn` when content appears (dialogs), `FadeVisibility` for overlays, empty states and the sidebar. All respect Windows reduced-motion; 150â€“350 ms.

## Learned on Borrower
- A filtered DataGrid is a `ListCollectionView` whose filter calls the manager's `Matches`; call `Refresh()` after any change that can alter statuses/balances.
- Keep the forgiving JSON reader (`JsonDataFile`, field aliases) untouched when adding fields: add aliases, never break old files.
- Known gap: strings set in code (header hint, empty state) update on the next refresh after a language switch, not instantly; `Reliability.Label` is still English (it lives in the shared Loan/Deposit model).

## Learned on Loans
- Dialogs, the details panel and other cards that sit on the always-dark sidebar surface use the `Sidebar{Success,Info,Warning,Error}{Fg,Bg}` tokens (bright in both themes). The normal `Status*` tokens follow the theme and are too dark on that surface in Light.
- Managers return validation as a code + number (`LoanIssue`), the view translates it (`Str_Loan_Err_*`). Model computed labels (`Loan.DueText`, `Installment.StateLabel`, reliability, collateral status) read their text with `Loc`.
- One `EnumTextConverter` (`ConverterParameter=Str_Loan_Status_`) shows any enum in the current language in grids and dropdowns.
- Not yet translated: `LoanSchedule.DescribePlan` / `Loan.PlanText`, the PDFs from `LoanDocuments`, and the reminder card.

## Learned on Deposits and the Lending Report
- Period filters are an enum (`DepositPeriod`) read from the ComboBoxItem `Tag`; `DepositManager.Matches` takes an optional `now` so the date logic can be checked without the clock.
- Report labels shared by several pages (`ReportCalculator`: period names, status labels, "N loan(s)") use `Str_Report_*` keys via `Loc`; page-specific text uses `Str_LendReport_*`.
- Dashboard numbers use `SetText` (pop only when the value changed) and the whole dashboard fades in once per refresh.
- Status badges and bars in report lists use `Status*` tokens (they sit on the theme card surface, not the sidebar).

## Learned on Accounts
- Same layout as Savings: actions card, accounts grid + footer summary, history card of the selected account, find sidebar (`Str_Account_*` keys; `AccountManager.Matches/Summarize/BuildExport`, `CheckAccount/CheckTransfer` return codes).
- The status filter defaults to "Open"; saving a closed account switches it to "All" so the row doesn't vanish.
- Ledger text built in `FinanceLedger` (history descriptions, `AccountMovement.SourceLabel`) reads `Loc` at refresh time; it updates on the next reload after a language switch.
- An account can be connected to one savings goal or one debt (`LinkedGoalId` / `LinkedDebtId`); the Savings and Debts money dialogs preselect that account.

## Learned on Debts
- Same layout as Savings; the sidebar holds two cards (Find, Payoff planner) and is 320 px wide. Strings are `Str_Debt_*`.
- `DebtManager` returns `DebtIssue` / `DebtEntryIssue` codes (`CheckDebt`, `CheckEntry`), plus `Matches`, `Summarize`, `BuildExport` (grid + both payoff plans).
- `DebtPlanner.Plan.Problem` is a `PlanProblem` code and `DebtPlanner.Duration` reads `Loc`; the view turns them into text.
- Debt status (`Open` / `DueSoon` / `PaidOff`) is computed on the model; `DueSoon` means due within 7 days.

## Language and Settings sections
- The saved language (`AppSettingsStore.Language`, "en"/"es") is applied in the `MainWindow` constructor with `LanguageManager.Apply`, before `InitializeComponent`, like the theme. Without that call no `Str_` key resolves. Only the UI culture follows the language; numbers and dates keep the Windows region and the Settings formats.
- Settings is split into sections (Appearance, Language, Security, Backup) chosen in a left list (`NavButtonStyle`); each section is a panel shown with `ShowSection`, and the last one stays selected. Backup holds the backups card and the "Your data" card.
- Every Settings card, dialog and message is localized (`Str_Settings_*`); dropdown entries with text (`FillChoices`) are rebuilt when the language changes. Services that show messages (`BackupService`, `PinService`) and the backup list labels read their text with `Loc`.

## List pages: row menu and summary footer
- Every DataGrid gets a right-click menu through `GridMenu.Attach(grid, build)` (`Themes/GridMenu.cs`). The row under the pointer is selected first. Use `GridMenu.FromButton(...)` so a menu entry presses the matching header button and inherits its enabled rules; use `GridMenu.Item(...)` when there is no button.
- The summary of the rows shown lives in a **footer under the DataGrid** (list card row 2, `Style="{StaticResource SummaryFooterCard}"` with `SummaryStatLabel` / `SummaryStatValue`), not in the options sidebar, so it stays visible when the sidebar is collapsed.
