# CoinTrace – UI & structure guide

Adapted from Smart Tools (`Smart-Finder/Smart Tools.WPF/Themes/ui-style-guide.md`). The Borrower page is the reference implementation; bring other pages up to this standard as they are touched.

## Structure (per feature)
- `Models/<X>Model.cs` – plain data only: enums, records, INotifyPropertyChanged items. No WPF types, no I/O. Namespace `CoinTrace.WPF.Models`. Started with Borrower; other models still live in `Controllers/*Model.cs` and move over one at a time.
- `Controllers/<X>Manager.cs` – all logic: load/save, rules, filtering (`Matches`), summaries (`Summarize`), export documents. No WPF controls. Namespace `CoinTrace.WPF.Services`.
- `View/<X>View.xaml(.cs)` – UI only: read controls, call the manager, render. Keep `x:Name` and handler names stable.

## Layout
- Content margin `16,8,16,16`. Actions card on top, list card below, options sidebar (280 px, `SidebarPanelStyle` > `SidebarGroupCardStyle` > `SidebarGroupHeader`) on the right, toggled by the `TuneVariant` button.
- Content cards = `CardStyle` + `CardHeader`. Empty state = `EmptyStateBadge` + bold line + muted hint + action (different text for "no data" and "no match").

## Strings
- Every user-facing string is `Str_<Area>_<Name>` in BOTH `Language/en.xaml` and `Language/es.xaml` (same key set; check with a key diff).
- XAML: `{DynamicResource Str_...}`. Code-behind: `Loc.Get(key)` / `Loc.Format(key, args)` (`Modules/Loc.cs`); the Borrower view wraps it as `T("Name")`.
- Enums shown to the user get one key per value (`Str_Borrower_Status_Active`) and a small text converter; never show `enum.ToString()`.
- Managers return codes (`BorrowerNameError`) not English text; the view translates them. Exception messages thrown by managers are developer-facing only.

## Colour and theme
- Only `{DynamicResource}` tokens in views. Set colours from code with `SetResourceReference` (never hex, never `TryFindResource`) so they follow Light/Dark switches. Overlay scrims are `Black` with `Opacity`.
- Status colours: `Status{Success,Info,Warning,Error}{Bg,Fg}`; chips/badges colour themselves with DataTriggers on the enum, not in the model.

## Controls and input
- Filter/option ComboBoxItems carry a `Tag` (enum name); code reads the Tag, never `SelectedIndex`.
- Handlers that can fire during `InitializeComponent` start with `if (!_viewConstructed) return;`.
- Destructive actions confirm, default focus on Cancel, and say why when blocked (e.g. a borrower with loans cannot be removed).

## Motion (`Themes/UiMotion.cs`)
- `Pop` when a count/badge value changes, `FadeIn` when content appears (dialogs), `FadeVisibility` for overlays, empty states and the sidebar. All respect Windows reduced-motion; 150–350 ms.

## Learned on Borrower
- A filtered DataGrid is a `ListCollectionView` whose filter calls the manager's `Matches`; call `Refresh()` after any change that can alter statuses/balances.
- Keep the forgiving JSON reader (`JsonDataFile`, field aliases) untouched when adding fields: add aliases, never break old files.
- Known gap: strings set in code (header hint, empty state) update on the next refresh after a language switch, not instantly; `Reliability.Label` is still English (it lives in the shared Loan/Deposit model).
