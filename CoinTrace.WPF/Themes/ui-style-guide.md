# CoinTrace â€“ UI & structure guide

Adapted from Smart Tools (`Smart-Finder/Smart Tools.WPF/Themes/ui-style-guide.md`). The Borrower page is the reference implementation; bring other pages up to this standard as they are touched.

## Structure (per feature)
- `Models/<X>Model.cs` â€“ plain data only: enums, records, INotifyPropertyChanged items. No WPF types, no I/O. Namespace `CoinTrace.WPF.Models`. Started with Borrower; other models still live in `Controllers/*Model.cs` and move over one at a time.
- `Controllers/<X>Manager.cs` â€“ all logic: load/save, rules, filtering (`Matches`), summaries (`Summarize`), export documents. No WPF controls. Namespace `CoinTrace.WPF.Services`.
- `View/<X>View.xaml(.cs)` â€“ UI only: read controls, call the manager, render. Keep `x:Name` and handler names stable.

## Look: soft glass / depth (2026-11-20 restyle)
- **Backdrop:** `RootGrid` in `MainWindow` paints `WindowBackdrop` (gradient) plus two faint `BackdropGlowA/B` ellipses; page roots and `ContentRoot` are `Transparent` (never paint `ContentBg` on a page root, it hides the glass). `ContentBg` remains only for wells inside cards and the lock overlay.
- **Surfaces:** `Glass1Bg` (page cards, `CardStyle`), `Glass2Bg` (raised: header card, tiles, footer, active tab), `InsetBg` (inputs, grid header, bar tracks), `StripeBg` (alternate grid rows), `GlassHoverBg` (hover bands). Edge = `GlassEdgeBrush` with `GlassBorderThickness` (1,1,1,2: the thicker bottom edge is the "lip"). `GlassSheenBrush` is the highlight on buttons. Dialogs/sidebar stay on the dark `SidebarBg` surface and use `Sidebar*` status tokens.
- **Shadows:** `DepthShadowSm/Md/Lg`. **Never put an Effect on a card that holds a DataGrid or a TextBox** (offscreen render, greyscale text, slow). Shadow-casting cards use a sibling caster layer filled with `GlassHostBase` (see `ElevatedCardHost`, the Home tiles, the header card, the sidebar) or are small static panels.
- **Radii:** `RadiusSm` 8, `RadiusMd` 10, `RadiusLg` 16, `RadiusXl` 22; cards 16, dialogs and sidebar 20.
- **Charts and report styles:** series colours are `ChartSeries1..6` / `ChartOther` (theme tokens, set with `SetResourceReference`); `KpiTile/KpiLabel/KpiValue/KpiSub/ReportSectionLabel/CardTitle/CardSubtitle` live in `Controls.xaml` (do not copy them into a view). Solid button colours (`ButtonSecondaryBg`...) and `DangerColor/WarningColor` (raw Colors for Style.Resources overrides) are in `Light.xaml`/`Dark.xaml`. Veils: `GlassScrim` (page) and `DeepScrim` (nested dialogs, photo overlays).
- Column widths need a `GridLength` token (`SidebarColumnWidth`, `SidebarColumnWidthWide`); a `Double` token (`SidebarWidth`) in `ColumnDefinition.Width` compiles but crashes the page at load.
- Text boxes / combo boxes use `InputInsetBg` (opaque, readable on cards and on the dark sidebar), not `InsetBg`.
- **Questions to the user are in-app modals, not Windows windows.** `AppDialog.Show(...)` is a drop-in for `MessageBox.Show` (same overloads and results); `AppModal.Card/Open` + `Session.Wait()` show any custom card (the CSV import) over a blurred scrim in `MainWindow` (`ModalScrim`, `ModalHost`). Never call `MessageBox.Show` or `ShowDialog` on a custom Window for a question. The OS file pickers (Open/Save/Folder) stay Windows dialogs. `AppModal.IsOpen` turns the page shortcuts off.
- No hex colours in views; no English literals in XAML (`Str_` keys in both language files).

## Layout
- Sizes come from tokens in `Controls.xaml`, never literals: `PageActionsMargin` (16,8,16,12), `PageContentMargin` (16,0,16,16), `SidebarWidth` (300), dialog cards `DialogWidthConfirm` (500, yes/no), `DialogWidthForm` (1100, editors), `DialogWidthWide` (1500); these are MaxWidth values: a dialog card is `HorizontalAlignment="Stretch"` with `MaxWidth` + `Margin="24,.."` so it fills a narrow window and stops at the token on a wide one.
- **Nothing on a page folds away (2026-12-20).** Search and filters live in an always-visible **filter bar** card between the actions card and the content (`FilterBarCard` > Grid `* | Auto` > WrapPanel of the search box (`FilterSearchBox` + `FilterSearchIcon`, hint text in `Tag`) and `FilterField` pairs (`FilterLabel` + `FilterComboBox`), Clear button in the Auto column). It wraps on a narrow window instead of hiding anything. There is no sidebar toggle button any more and no remembered open/closed state.
- Page order: actions card on top, filter bar, then the content grid (`Grid.Row="1"`). Lists take the full width. Pages with extra panels that are not filters (Expenses: budgets + by category, Income: by category, Debts: payoff planner) keep them in a fixed right column `InsightsPanel` (`SidebarWidth`, `SidebarPanelStyle` > `SidebarGroupCardStyle` > `SidebarGroupHeader`), always shown. Never add a collapsible card or a hide/show toggle for options.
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
- Same layout as Savings; the side panel holds the Payoff planner (search and filters are in the filter bar) and is 320 px wide. Strings are `Str_Debt_*`.
- `DebtManager` returns `DebtIssue` / `DebtEntryIssue` codes (`CheckDebt`, `CheckEntry`), plus `Matches`, `Summarize`, `BuildExport` (grid + both payoff plans).
- `DebtPlanner.Plan.Problem` is a `PlanProblem` code and `DebtPlanner.Duration` reads `Loc`; the view turns them into text.
- Debt status (`Open` / `DueSoon` / `PaidOff`) is computed on the model; `DueSoon` means due within 7 days.

## Language and Settings sections
- The saved language (`AppSettingsStore.Language`, "en"/"es") is applied in the `MainWindow` constructor with `LanguageManager.Apply`, before `InitializeComponent`, like the theme. Without that call no `Str_` key resolves. Only the UI culture follows the language; numbers and dates keep the Windows region and the Settings formats.
- Settings is split into sections (Appearance, Language, Security, Backup) chosen in a left list (`NavButtonStyle`); each section is a panel shown with `ShowSection`, and the last one stays selected. Backup holds the backups card and the "Your data" card.
- Every Settings card, dialog and message is localized (`Str_Settings_*`); dropdown entries with text (`FillChoices`) are rebuilt when the language changes. Services that show messages (`BackupService`, `PinService`) and the backup list labels read their text with `Loc`.

## List pages: row menu and summary footer
- Every DataGrid gets a right-click menu through `GridMenu.Attach(grid, build)` (`Themes/GridMenu.cs`). The row under the pointer is selected first. Use `GridMenu.FromButton(...)` so a menu entry presses the matching header button and inherits its enabled rules; use `GridMenu.Item(...)` when there is no button.
- The summary of the rows shown lives in a **footer under the DataGrid** (list card row 2, `Style="{StaticResource SummaryFooterCard}"` with `SummaryStatLabel` / `SummaryStatValue`), not in a side panel.
## Loans: Active / Completed tabs, Deposits: payment history
- The Loans list has two tabs (SectionTabStyle, `LoanSection` in the filter, not a Find choice): *Active* = still owing, *Completed* = paid in full. Completed swaps the balance/status/end columns for **Finished** (paid-off date + an on-time chip) and sorts newest first; the footer adds on-time / paid-late counts. A loan that changes tab (paid off, or saved as paid) is followed by `SelectAndReveal`.
- "On time" comes from the schedule, the same rule as borrower reliability: every paid instalment within `LoanSchedule.OnTimeToleranceDays` of its due date (`Loan.FinishedOnTime` / `CompletionText` / `CompletedOn`; null until a schedule exists).
- Deposits shows a **Payment history** card (inside the list card, above the footer) for the loan of the selected deposit: last payment, count, paid so far, left, and every payment newest first with the running totals (`DepositManager.HistoryFor`).
## Quality of life (shell level)
- **Home overview** (`HomeOverview.Build`): overdue, due this week, still owed, this month's bills; each tile opens its page. Numbers are recomputed every time Home is shown.
- **Daily reminder** (`ReminderService.NotifyIfDue`, called from `MainWindow_Loaded`): one toast a day, counts only (no names or amounts), switch in Settings > Appearance. A day with nothing due does not use up the day.
- **Undo after delete**: a page calls `UndoService.Offer(message, restoreAction)` after a successful delete; `MainWindow` shows the bar for 8 s. Restoring re-adds through the manager, so the record gets a new id. Done for Expenses, Income and Deposits; Borrowers/Loans/Savings/Debts/Accounts delete with side effects and are not covered yet.
- **Ctrl+N / Ctrl+F** work on every page through `FindName` (the "new" buttons are listed in `MainWindow.NewButtonNames`; search is the control named `TxtSearch`, always on screen in the filter bar). Esc and Enter in dialogs were already handled per page.
- **Remembered layout**: folded sections of the app navigation, and the Loans tab (`AppSettingsStore`). Filters are deliberately not remembered, so a forgotten filter can't hide records.

## Glass theme (third theme, 2026-11-20)
- `Themes/Glass.xaml` has the same keys as Light/Dark but translucent surfaces (cards 15-30 % white, sidebar and inputs dark glass). `ThemeManager` swaps it like the others (`AppSettingsStore.ThemeGlass`, Settings > Appearance, the sidebar button cycles Light > Dark > Glass).
- The window itself is made see-through by `Themes/GlassWindow.cs` (`GlassWindow.Apply(window, on)`): Windows 11 system backdrop (acrylic) or the Windows 10 accent policy; with no support the theme still works over a plain dark window. `MainWindow` calls it on `SourceInitialized` and on every theme change. Smart Tools has a copy (`Modules/GlassWindow.cs`) plus `FixSecondaryWindows`, which gives dialog windows an opaque dark background while Glass is on.
- A new theme token must be added to **all three** theme files. Never paint an opaque `ContentBg` on a page root (it hides the blur).

## Quality of life added 2026-11-20
- **Ctrl+K command palette** (`View/CommandPalette.cs`): pages, actions (New loan / expense / income, Back up now, change theme, Lock) and borrowers by name; empty box lists pinned + recent pages. `MainWindow.ShowCommandPalette` builds the action list.
- **Home**: "Coming up" (`UpcomingBuilder` in `Controllers/HomeOverview.cs`: overdue or due within 14 days, with Record payment / Mark paid after a confirmation), Pinned and Recently opened pages (`AppSettingsStore.FavoritePages/RecentPages`; right-click a tile to pin).
- **Remembered sort**: `Themes/SortMemory.cs`, switched on for every named DataGrid by the implicit style; stored in settings.json as `GridSorts`. Filters are not remembered on purpose.
- **Saved-file modal**: `AppDialog.ShowSaved(owner, title, path)` (Open file / Show in folder / Close) after exports.
- **Undo** now also covers Borrowers, Loans (with payments and collateral; collateral photos are only deleted when the undo offer ends), Savings goals/entries, Debts/entries, Accounts and account movements. IDs are new after an undo.
- Pages that do not merge `DialogStyles.xaml` keep a local copy of `AmountHeader`: change all copies together.
- **Readable fields and popups (2026-11-20):** text boxes / combo boxes use `InputInsetBg` + `InputBorder`, chosen to differ clearly from both a card and the sidebar in every theme. Anything that floats over page text (combo drop-downs, context menus, submenus, tooltips, in-app modals) uses the **opaque** `PopupBg` / `PopupBorder`; page dialog cards use `DialogBg`. Never use `CardBg` / `Glass*` for a floating surface: in Glass they are see-through.
