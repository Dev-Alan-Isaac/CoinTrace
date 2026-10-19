using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Services;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Asks the main window to switch pages (used by the Tools pages to jump
    /// between Calculators and Projects).
    /// </summary>
    public static class ToolsNavigation
    {
        public const string Calculators = "Calculators";
        public const string Projects = "Projects";

        /// <summary>Raised with the page name; MainWindow listens.</summary>
        public static event Action<string> Requested;

        /// <summary>The project the Projects page should select next time it's shown.</summary>
        public static int PendingProjectId { get; set; }

        /// <summary>Which calculator page <see cref="Calculators"/> opens (default: Home &amp; Construction).</summary>
        public static CalcGroup CalculatorGroup { get; private set; } = CalcGroup.HomeConstruction;

        public static void Go(string page, int projectId = 0)
        {
            if (projectId > 0) PendingProjectId = projectId;
            if (page == Calculators) CalculatorGroup = CalcGroup.HomeConstruction;
            Requested?.Invoke(page);
        }

        public static void GoCalculators(CalcGroup group)
        {
            CalculatorGroup = group;
            Requested?.Invoke(Calculators);
        }
    }

    /// <summary>
    /// Interaction logic for CalculatorsView.xaml
    ///
    /// Every calculator is described in CalcCatalog (inputs + math, all metric).
    /// This page builds the form for the chosen one, converts what's typed from
    /// the chosen unit system, runs it on every change and shows the result.
    /// Results can be added to a saved project, a debt or a savings goal.
    /// Values are remembered (in metric) while the app is open.
    /// </summary>
    public partial class CalculatorsView : UserControl
    {
        private static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xEF, 0x44, 0x44));

        private Calculator _calc;
        private CalcOutput _output;
        private bool _building;

        // Per calculator: the values in metric, and whether the user changed any.
        private readonly Dictionary<string, CalcValues> _memory = new Dictionary<string, CalcValues>();
        private readonly HashSet<string> _edited = new HashSet<string>();
        private static readonly Dictionary<CalcGroup, string> LastCalcIds = new Dictionary<CalcGroup, string>();

        private readonly CalcGroup _group;
        private readonly ListCollectionView _list;   // this page's calculators only (own view: pages must not share filters)

        // Input key -> its row (for show/hide) and its editor.
        private readonly Dictionary<string, FrameworkElement> _rows = new Dictionary<string, FrameworkElement>();
        private readonly Dictionary<string, Control> _editors = new Dictionary<string, Control>();

        private int _lastProjectId;

        private sealed class ProjectChoice
        {
            public Project Project { get; set; }
            public string Label { get; set; }
            public override string ToString() => Label;
        }

        public CalculatorsView(CalcGroup group)
        {
            InitializeComponent();
            _group = group;

            if (Enum.TryParse(CalcCatalog.GroupIcon(group), out MaterialDesignThemes.Wpf.PackIconKind icon))
                IconPage.Kind = icon;

            _list = new ListCollectionView(CalcCatalog.ByGroup(group).ToList());
            ListCalcs.ItemsSource = _list;

            _building = true;
            (Units.Imperial ? RbImperial : RbMetric).IsChecked = true;
            _building = false;

            Loaded += (s, e) =>
            {
                ApplyGroupText();
                if (ListCalcs.SelectedItem == null)
                {
                    var first = CalcCatalog.ByGroup(_group).First();
                    ListCalcs.SelectedItem = (LastCalcIds.TryGetValue(_group, out var id) ? CalcCatalog.Find(id) : null) ?? first;
                }
                else
                    Recompute();   // currency / records may have changed on another page
            };
        }

        /// <summary>Page title, subtitle and list label in the current language (re-read each time the page is shown).</summary>
        private void ApplyGroupText()
        {
            TxtPageTitle.Text = CalcCatalog.GroupLabel(_group);
            TxtPageSubtitle.Text = CalcCatalog.GroupSubtitle(_group);
            TxtListLabel.Text = CalcCatalog.GroupLabel(_group).ToUpperInvariant();
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        // ================================================================ catalog

        private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            var q = (TxtSearch.Text ?? string.Empty).Trim();
            TxtSearchPlaceholder.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var view = _list;
            view.Filter = q.Length == 0 ? null : new Predicate<object>(o =>
            {
                var c = (Calculator)o;
                return Contains(c.Name, q) || Contains(c.Description, q) || Contains(c.GroupLabel, q);
            });
            bool any = !view.IsEmpty;
            TxtNoMatch.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            if (any && (ListCalcs.SelectedItem == null || !view.Contains(ListCalcs.SelectedItem)))
            {
                view.MoveCurrentToFirst();
                ListCalcs.SelectedItem = view.CurrentItem;
            }
        }

        private static bool Contains(string text, string q) => (text ?? string.Empty).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;

        private void ListCalcs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ListCalcs.SelectedItem is Calculator calc && calc != _calc)
            {
                _calc = calc;
                LastCalcIds[_group] = calc.Id;
                BuildForm();
            }
        }

        /// <summary>Lets the page's sidebar scroll when the wheel is over the list.</summary>
        private void List_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Handled) return;
            e.Handled = true;
            var parent = ((FrameworkElement)sender).Parent as UIElement;
            parent?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = sender });
        }

        // ================================================================ units

        private void Units_Checked(object sender, RoutedEventArgs e)
        {
            if (_building) return;
            AppSettingsStore.UnitSystem = RbImperial.IsChecked == true ? AppSettingsStore.UnitsImperial : AppSettingsStore.UnitsMetric;
            AppSettingsStore.Save();

            // Untouched calculators start again from the nice round defaults for this unit system;
            // edited ones keep their values (converted).
            foreach (var id in _memory.Keys.Where(k => !_edited.Contains(k)).ToList())
                _memory.Remove(id);
            BuildForm();
            TxtHeaderHint.Text = Units.Imperial
                ? Loc.Get("Str_CalcUi_ImperialHint")
                : Loc.Get("Str_CalcUi_MetricHint");
        }

        // ================================================================ form

        private CalcValues Values
        {
            get
            {
                if (_calc == null) return new CalcValues();
                if (!_memory.TryGetValue(_calc.Id, out var v))
                    _memory[_calc.Id] = v = CalcValues.Defaults(_calc);
                return v;
            }
        }

        private void BuildForm()
        {
            _rows.Clear();
            _editors.Clear();
            PanelInputs.Children.Clear();
            TxtActionResult.Text = string.Empty;
            BtnOpenProjects.Visibility = Visibility.Collapsed;
            if (_calc == null) return;

            _building = true;
            IconCalc.Kind = Enum.TryParse(_calc.Icon, out MaterialDesignThemes.Wpf.PackIconKind kind) ? kind : MaterialDesignThemes.Wpf.PackIconKind.Calculator;
            TxtCalcName.Text = _calc.Name;
            TxtCalcDescription.Text = _calc.Description;
            BtnUseMyData.Visibility = _calc.CanUseMyData ? Visibility.Visible : Visibility.Collapsed;

            var values = Values;
            foreach (var input in _calc.Inputs)
            {
                var row = BuildInput(input, values);
                _rows[input.Key] = row;
                PanelInputs.Children.Add(row);
            }
            _building = false;
            UpdateVisibility();
            Recompute();
        }

        private FrameworkElement BuildInput(CalcInput input, CalcValues values)
        {
            var row = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };

            if (input.Qty == Qty.Toggle)
            {
                var check = new CheckBox { Content = input.Label, IsChecked = values.On(input.Key), Margin = new Thickness(0, 6, 0, 0), Tag = input };
                check.Checked += Input_Changed;
                check.Unchecked += Input_Changed;
                _editors[input.Key] = check;
                row.Children.Add(check);
            }
            else
            {
                var label = new TextBlock { Text = input.Label, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
                label.SetResourceReference(TextBlock.ForegroundProperty, "SidebarText");
                row.Children.Add(label);

                if (input.Qty == Qty.Choice)
                {
                    var combo = new ComboBox { ItemsSource = input.Choices, SelectedIndex = Math.Max(0, Math.Min(input.Choices.Length - 1, values.Choice(input.Key))), Tag = input };
                    combo.SelectionChanged += Input_Changed;
                    _editors[input.Key] = combo;
                    row.Children.Add(combo);
                }
                else
                {
                    var grid = new Grid();
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var box = new TextBox { Text = FormatInput(Units.FromMetric(input.Qty, values[input.Key]), input.Qty), Tag = input };
                    box.SetResourceReference(StyleProperty, "AmountTextBoxStyle");
                    box.TextChanged += Input_Changed;
                    box.GotKeyboardFocus += (s, e) => box.SelectAll();
                    _editors[input.Key] = box;
                    grid.Children.Add(box);

                    var unit = UnitLabel(input.Qty);
                    if (unit.Length > 0)
                    {
                        var u = new TextBlock { Text = unit, MinWidth = 44, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
                        u.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
                        Grid.SetColumn(u, 1);
                        grid.Children.Add(u);
                    }
                    row.Children.Add(grid);
                }
            }

            if (!string.IsNullOrWhiteSpace(input.Hint))
            {
                var hint = new TextBlock { Text = input.Hint, FontSize = 10.5, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap };
                hint.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
                row.Children.Add(hint);
            }
            return row;
        }

        private static string UnitLabel(Qty q)
        {
            if (q == Qty.Money) return AppSettingsStore.CurrencySymbol;
            if (q.ToString().StartsWith("PricePer", StringComparison.Ordinal)) return $"{AppSettingsStore.CurrencySymbol} {Units.Symbol(q)}";
            return Units.Symbol(q);
        }

        /// <summary>A value for the text box: no thousands separators, up to 4 decimals.</summary>
        private static string FormatInput(double v, Qty q)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "0";
            string pattern = Units.IsMoney(q) ? "0.##" : q == Qty.Count ? "0.##" : "0.####";
            return Math.Round(v, 6).ToString(pattern, CultureInfo.CurrentCulture);
        }

        private static bool TryNumber(string text, out double value)
        {
            var raw = (text ?? string.Empty).Replace("%", string.Empty).Trim();
            var symbol = AppSettingsStore.CurrencySymbol;
            if (!string.IsNullOrEmpty(symbol)) raw = raw.Replace(symbol, string.Empty).Trim();
            value = 0;
            if (raw.Length == 0) return false;
            return double.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                || double.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
        }

        private void Input_Changed(object sender, EventArgs e)
        {
            if (_building || _calc == null) return;
            if (!((sender as FrameworkElement)?.Tag is CalcInput input)) return;
            var values = Values;
            switch (sender)
            {
                case CheckBox c: values[input.Key] = c.IsChecked == true ? 1 : 0; break;
                case ComboBox c: values[input.Key] = Math.Max(0, c.SelectedIndex); break;
                case TextBox t:
                    // Invalid text keeps the last good value; Recompute reports it.
                    if (TryNumber(t.Text, out var shown)) values[input.Key] = Units.ToMetric(input.Qty, shown);
                    break;
            }
            _edited.Add(_calc.Id);
            if (input.Qty == Qty.Choice || input.Qty == Qty.Toggle) UpdateVisibility();
            Recompute();
        }

        private void UpdateVisibility()
        {
            if (_calc == null) return;
            var values = Values;
            foreach (var input in _calc.Inputs)
                if (_rows.TryGetValue(input.Key, out var row))
                    row.Visibility = input.IsVisible(values) ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>First problem with what's typed in a visible box, or null.</summary>
        private string InputProblem()
        {
            var values = Values;
            foreach (var input in _calc.Inputs)
            {
                if (!input.IsVisible(values) || !(_editors.TryGetValue(input.Key, out var editor) && editor is TextBox box)) continue;
                if (!TryNumber(box.Text, out var shown)) return Loc.Format("Str_CalcUi_EnterNumber", input.Label);
                if (shown < input.Min) return Loc.Format("Str_CalcUi_BelowMin", input.Label, Units.Number(input.Min));
                if (shown > input.Max) return Loc.Format("Str_CalcUi_AboveMax", input.Label, Units.Number(input.Max) + (input.Qty == Qty.Percent ? "%" : string.Empty));
            }
            return null;
        }

        private void BtnReset_Click(object sender, RoutedEventArgs e)
        {
            if (_calc == null) return;
            _memory.Remove(_calc.Id);
            _edited.Remove(_calc.Id);
            BuildForm();
        }

        private void BtnUseMyData_Click(object sender, RoutedEventArgs e)
        {
            if (_calc == null || !_calc.CanUseMyData) return;
            Finance.Refresh();
            CalcValues mine;
            try
            {
                mine = BudgetAnalyzerCalc.FromRecords(IncomeManager.Instance.Incomes, DepositManager.Instance.Deposits, ExpenseManager.Instance.Expenses,
                                                      SavingsManager.Instance.Entries, DebtManager.Instance.Entries, DateTime.Today);
            }
            catch (Exception ex)
            {
                TxtHeaderHint.Text = Loc.Format("Str_CalcUi_ReadRecordsFailed", ex.Message);
                return;
            }
            if (mine == null)
            {
                TxtHeaderHint.Text = Loc.Get("Str_CalcUi_NoRecords");
                return;
            }
            var values = Values;
            foreach (var key in new[] { "income", "needs", "wants", "saving" }) values[key] = mine[key];
            _edited.Add(_calc.Id);
            BuildForm();
            var end = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            TxtHeaderHint.Text = Loc.Format("Str_CalcUi_MonthlyAverages", end.AddMonths(-3).ToString("MMM"), end.AddMonths(-1).ToString("MMM yyyy"));
        }

        // ================================================================ results

        private void Recompute()
        {
            PanelMain.Children.Clear();
            GridLines.Children.Clear();
            GridLines.RowDefinitions.Clear();
            GridLines.ColumnDefinitions.Clear();
            _output = null;
            if (_calc == null) return;

            var problem = InputProblem();
            if (problem != null)
            {
                ShowWarning(problem);
                TxtSummary.Text = string.Empty;
                ShowActions(null);
                return;
            }

            try
            {
                _output = _calc.Compute(Values);
            }
            catch (Exception ex)
            {
                ShowWarning(Loc.Format("Str_CalcUi_CouldntWorkOut", ex.Message));
                ShowActions(null);
                return;
            }

            var mains = _output.Lines.Where(l => l.Main).ToList();
            PanelMain.Columns = mains.Count >= 3 ? 3 : Math.Max(1, mains.Count);
            foreach (var line in mains)
                PanelMain.Children.Add(MainCard(line));

            GridLines.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            GridLines.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            int r = 0;
            foreach (var line in _output.Lines.Where(l => !l.Main))
            {
                GridLines.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var border = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 6, 0, 6) };
                border.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
                Grid.SetRow(border, r);
                Grid.SetColumnSpan(border, 2);
                GridLines.Children.Add(border);

                var label = new StackPanel { Margin = new Thickness(0, 6, 12, 6) };
                var lt = new TextBlock { Text = line.Label, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
                lt.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
                label.Children.Add(lt);
                if (!string.IsNullOrEmpty(line.Note))
                {
                    var nt = new TextBlock { Text = line.Note, FontSize = 10.5, TextWrapping = TextWrapping.Wrap };
                    nt.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                    label.Children.Add(nt);
                }
                Grid.SetRow(label, r);
                GridLines.Children.Add(label);

                var value = new TextBlock { Text = line.Text, FontFamily = new FontFamily("Consolas"), FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 6) };
                value.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
                Grid.SetRow(value, r);
                Grid.SetColumn(value, 1);
                GridLines.Children.Add(value);
                r++;
            }

            TxtSummary.Text = _output.Summary ?? string.Empty;
            TxtSummary.Visibility = string.IsNullOrEmpty(_output.Summary) ? Visibility.Collapsed : Visibility.Visible;
            if (string.IsNullOrEmpty(_output.Warning)) BorderWarning.Visibility = Visibility.Collapsed;
            else ShowWarning(_output.Warning);
            ShowActions(_output);
        }

        private FrameworkElement MainCard(CalcResultLine line)
        {
            var card = new Border { Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 10, 12, 10), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.BackgroundProperty, "AccentColorSubtle");
            card.SetResourceReference(Border.BorderBrushProperty, "AccentColor");
            var stack = new StackPanel();
            var label = new TextBlock { Text = line.Label, FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            var value = new TextBlock { Text = line.Text, FontFamily = new FontFamily("Consolas"), FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            value.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            stack.Children.Add(label);
            stack.Children.Add(value);
            if (!string.IsNullOrEmpty(line.Note))
            {
                var note = new TextBlock { Text = line.Note, FontSize = 10.5, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
                note.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                stack.Children.Add(note);
            }
            card.Child = stack;
            return card;
        }

        private void ShowWarning(string text)
        {
            TxtWarning.Text = text;
            BorderWarning.Visibility = Visibility.Visible;
        }

        private void ShowActions(CalcOutput o)
        {
            bool lines = o != null && o.ProjectLines.Count > 0;
            PanelProjectLines.Visibility = lines ? Visibility.Visible : Visibility.Collapsed;
            ListProjectLines.ItemsSource = lines ? o.ProjectLines : null;
            BtnAddToProject.Visibility = lines ? Visibility.Visible : Visibility.Collapsed;
            BtnAddDebt.Visibility = o?.Debt != null && o.Debt.Balance > 0m ? Visibility.Visible : Visibility.Collapsed;
            BtnCreateGoal.Visibility = o?.Goal != null && o.Goal.Target > 0m ? Visibility.Visible : Visibility.Collapsed;
            LblCreateGoal.Text = o?.Goal != null ? Loc.Format("Str_CalcUi_SaveFor", o.Goal.Name) : Loc.Get("Str_CalcUi_CreateSavingsGoal");
        }

        private void ShowDone(string text, bool openProjects)
        {
            TxtActionResult.Text = text;
            TxtActionResult.SetResourceReference(TextBlock.ForegroundProperty, "AccentColor");
            BtnOpenProjects.Visibility = openProjects ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BtnOpenProjects_Click(object sender, RoutedEventArgs e) => ToolsNavigation.Go(ToolsNavigation.Projects, _lastProjectId);

        // ================================================================ overlays

        private bool IsOverlayOpen => OverlayScrim.Visibility == Visibility.Visible;

        private void ShowOverlay(FrameworkElement card)
        {
            ProjectCard.Visibility = card == ProjectCard ? Visibility.Visible : Visibility.Collapsed;
            DebtCard.Visibility = card == DebtCard ? Visibility.Visible : Visibility.Collapsed;
            GoalCard.Visibility = card == GoalCard ? Visibility.Visible : Visibility.Collapsed;
            OverlayScrim.Visibility = Visibility.Visible;
            GlassBackdrop.Show(OverlayScrim);
        }

        private void CloseOverlay()
        {
            OverlayScrim.Visibility = Visibility.Collapsed;
            GlassBackdrop.Hide(OverlayScrim);
            ProjectCard.Visibility = Visibility.Collapsed;
            DebtCard.Visibility = Visibility.Collapsed;
            GoalCard.Visibility = Visibility.Collapsed;
        }

        private void FocusLater(IInputElement element) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));
        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();
        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void CalculatorsView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsOverlayOpen) return;
            if (e.Key == Key.Escape) { CloseOverlay(); e.Handled = true; return; }
            if (e.Key != Key.Enter || Keyboard.FocusedElement is Button) return;

            if (ProjectCard.Visibility == Visibility.Visible && BtnProjectConfirm.IsEnabled && !CmbProject.IsDropDownOpen)
            {
                SaveToProject();
                e.Handled = true;
            }
            else if (DebtCard.Visibility == Visibility.Visible && BtnDebtConfirm.IsEnabled)
            {
                SaveDebt();
                e.Handled = true;
            }
            else if (GoalCard.Visibility == Visibility.Visible && BtnGoalConfirm.IsEnabled && !DpGoalDate.IsKeyboardFocusWithin)
            {
                SaveGoal();
                e.Handled = true;
            }
        }

        private static void SetMessage(TextBlock target, string text, bool error)
        {
            target.Text = text;
            if (error) target.Foreground = ErrorBrush;
            else target.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
        }

        private static bool TryAmount(string text, out decimal value)
        {
            var raw = (text ?? string.Empty).Trim();
            if (raw.Length == 0) { value = 0m; return true; }
            return (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                    || decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value)) && value >= 0m;
        }

        private static string AmountText(decimal v) => v.ToString("0.##", CultureInfo.CurrentCulture);

        // ================================================================ add to project

        private void BtnAddToProject_Click(object sender, RoutedEventArgs e)
        {
            if (_output == null || _output.ProjectLines.Count == 0) return;
            var projects = ProjectManager.Instance;
            try { projects.EnsureLoaded(); }
            catch (Exception ex) { ShowDone(Loc.Format("Str_CalcUi_CouldntOpenProjects", ex.Message), false); return; }

            var choices = new List<ProjectChoice> { new ProjectChoice { Label = Loc.Get("Str_CalcUi_NewProjectChoice") } };
            choices.AddRange(projects.Projects.OrderByDescending(p => p.UpdatedAt).ThenByDescending(p => p.Id)
                .Select(p => new ProjectChoice { Project = p, Label = $"{p.Name} ({p.GrandTotal.ToMoney()})" }));
            CmbProject.ItemsSource = choices;
            CmbProject.SelectedItem = choices.FirstOrDefault(c => c.Project != null && c.Project.Id == _lastProjectId)
                                      ?? (choices.Count > 1 ? choices[1] : choices[0]);
            TxtNewProjectName.Text = string.Empty;

            ListAddLines.ItemsSource = _output.ProjectLines;
            decimal total = _output.ProjectLines.Sum(l => l.Total);
            TxtProjectSubtitle.Text = Loc.Format(_output.ProjectLines.Count == 1 ? "Str_CalcUi_LinesFromOne" : "Str_CalcUi_LinesFromMany", _output.ProjectLines.Count, _calc.Name, total.ToMoney());
            ValidateProjectChoice();
            ShowOverlay(ProjectCard);
            FocusLater(((ProjectChoice)CmbProject.SelectedItem).Project == null ? (IInputElement)TxtNewProjectName : CmbProject);
        }

        private void ProjectEditor_Changed(object sender, EventArgs e)
        {
            if (IsLoaded && ProjectCard.Visibility == Visibility.Visible) ValidateProjectChoice();
        }

        private bool ValidateProjectChoice()
        {
            var choice = CmbProject.SelectedItem as ProjectChoice;
            bool isNew = choice != null && choice.Project == null;
            PanelNewProject.Visibility = isNew ? Visibility.Visible : Visibility.Collapsed;
            BtnProjectConfirm.Content = isNew ? Loc.Get("Str_CalcUi_CreateAndAdd") : Loc.Get("Str_CalcUi_Add");
            BtnProjectConfirm.IsEnabled = false;
            if (choice == null) { SetMessage(TxtProjectValidation, Loc.Get("Str_CalcUi_PickProject"), false); return false; }
            if (isNew)
            {
                var error = ProjectManager.Instance.ValidateProject(new Project { Name = TxtNewProjectName.Text });
                if (error != null) { SetMessage(TxtProjectValidation, error, TxtNewProjectName.Text.Trim().Length > 0); return false; }
                SetMessage(TxtProjectValidation, Loc.Get("Str_CalcUi_NewProjectNote"), false);
            }
            else
            {
                SetMessage(TxtProjectValidation, Loc.Format(choice.Project.LineCount == 1 ? "Str_CalcUi_HasLinesOne" : "Str_CalcUi_HasLinesMany", choice.Project.Name, choice.Project.LineCount), false);
            }
            BtnProjectConfirm.IsEnabled = true;
            return true;
        }

        private void BtnProjectConfirm_Click(object sender, RoutedEventArgs e) => SaveToProject();

        private void SaveToProject()
        {
            if (!ValidateProjectChoice() || _output == null) return;
            var projects = ProjectManager.Instance;
            var choice = (ProjectChoice)CmbProject.SelectedItem;
            Project target = choice.Project;
            try
            {
                if (target == null) target = projects.AddProject(new Project { Name = TxtNewProjectName.Text });
                var added = projects.AddLines(target, ProjectManager.FromSuggestions(_output.ProjectLines, _calc.Name));
                _lastProjectId = target.Id;
                CloseOverlay();
                ShowDone(Loc.Format(added.Count == 1 ? "Str_CalcUi_AddedLinesOne" : "Str_CalcUi_AddedLinesMany", added.Count, target.Name, target.GrandTotal.ToMoney()), true);
            }
            catch (Exception ex)
            {
                SetMessage(TxtProjectValidation, Loc.Format("Str_Proj_CouldntSave", ex.Message), true);
            }
        }

        // ================================================================ add as debt

        private void BtnAddDebt_Click(object sender, RoutedEventArgs e)
        {
            var d = _output?.Debt;
            if (d == null) return;
            TxtDebtName.Text = d.Name;
            TxtDebtLender.Text = string.Empty;
            TxtDebtBalance.Text = AmountText(d.Balance);
            TxtDebtRate.Text = d.InterestRate > 0m ? AmountText(d.InterestRate) : string.Empty;
            TxtDebtMinimum.Text = d.MinimumPayment > 0m ? AmountText(d.MinimumPayment) : string.Empty;
            TxtDebtSubtitle.Text = d.InterestRate == 0m && d.Kind == DebtKind.PersonalLoan
                ? Loc.Get("Str_CalcUi_DebtAddOnNote")
                : Loc.Get("Str_CalcUi_DebtTrackNote");
            ValidateDebt();
            ShowOverlay(DebtCard);
            FocusLater(TxtDebtName);
        }

        private void DebtEditor_Changed(object sender, EventArgs e)
        {
            if (IsLoaded && DebtCard.Visibility == Visibility.Visible) ValidateDebt();
        }

        private Debt ValidateDebt()
        {
            BtnDebtConfirm.IsEnabled = false;
            if (!TryAmount(TxtDebtBalance.Text, out var balance) || !TryAmount(TxtDebtRate.Text, out var rate) || !TryAmount(TxtDebtMinimum.Text, out var minimum))
            {
                SetMessage(TxtDebtValidation, Loc.Get("Str_CalcUi_ValAmounts"), true);
                return null;
            }
            var details = new Debt
            {
                Name = TxtDebtName.Text,
                Lender = TxtDebtLender.Text,
                Kind = _output?.Debt?.Kind ?? DebtKind.Other,
                OpeningBalance = balance,
                InterestRate = rate,
                MinimumPayment = minimum,
                StartDate = DateTime.Today,
                DueDay = DateTime.Today.Day
            };
            var error = DebtManager.Instance.ValidateDebt(details);
            if (error != null) { SetMessage(TxtDebtValidation, error, true); return null; }
            if (balance <= 0m) { SetMessage(TxtDebtValidation, Loc.Get("Str_CalcUi_ValBalance"), true); return null; }
            SetMessage(TxtDebtValidation, Loc.Format("Str_CalcUi_DebtPreview", balance.ToMoney(), details.DueDay), false);
            BtnDebtConfirm.IsEnabled = true;
            return details;
        }

        private void BtnDebtConfirm_Click(object sender, RoutedEventArgs e) => SaveDebt();

        private void SaveDebt()
        {
            var details = ValidateDebt();
            if (details == null) return;
            try
            {
                DebtManager.Instance.EnsureLoaded();
                DebtManager.Instance.AddDebt(details);
            }
            catch (Exception ex)
            {
                SetMessage(TxtDebtValidation, Loc.Format("Str_Proj_CouldntSave", ex.Message), true);
                return;
            }
            CloseOverlay();
            ShowDone(Loc.Format("Str_CalcUi_DebtAdded", details.Name.Trim(), details.OpeningBalance.ToMoney()), false);
        }

        // ================================================================ savings goal

        private void BtnCreateGoal_Click(object sender, RoutedEventArgs e)
        {
            var g = _output?.Goal;
            if (g == null) return;
            TxtGoalName.Text = g.Name;
            TxtGoalTarget.Text = AmountText(g.Target);
            DpGoalDate.SelectedDate = g.TargetDate;
            TxtGoalSubtitle.Text = Loc.Get("Str_CalcUi_GoalTrackNote");
            ValidateGoal();
            ShowOverlay(GoalCard);
            FocusLater(TxtGoalName);
        }

        private void GoalEditor_Changed(object sender, EventArgs e)
        {
            if (IsLoaded && GoalCard.Visibility == Visibility.Visible) ValidateGoal();
        }

        private SavingsGoal ValidateGoal()
        {
            BtnGoalConfirm.IsEnabled = false;
            if (!TryAmount(TxtGoalTarget.Text, out var target))
            {
                SetMessage(TxtGoalValidation, Loc.Get("Str_Proj_ValTarget"), true);
                return null;
            }
            var details = new SavingsGoal
            {
                Name = TxtGoalName.Text,
                Type = _output?.Goal?.Type ?? SavingsGoalType.Other,
                TargetAmount = target,
                TargetDate = DpGoalDate.SelectedDate?.Date
            };
            var error = SavingsManager.Instance.ValidateGoal(details);
            if (error != null) { SetMessage(TxtGoalValidation, error, true); return null; }
            if (details.TargetDate.HasValue)
            {
                int months = Math.Max(1, (details.TargetDate.Value.Year - DateTime.Today.Year) * 12 + details.TargetDate.Value.Month - DateTime.Today.Month);
                SetMessage(TxtGoalValidation, Loc.Format(months == 1 ? "Str_Proj_AboutPerMonthOne" : "Str_Proj_AboutPerMonthMany", (target / months).ToMoney(), months), false);
            }
            else SetMessage(TxtGoalValidation, Loc.Get("Str_Proj_PickDateHint"), false);
            BtnGoalConfirm.IsEnabled = true;
            return details;
        }

        private void BtnGoalConfirm_Click(object sender, RoutedEventArgs e) => SaveGoal();

        private void SaveGoal()
        {
            var details = ValidateGoal();
            if (details == null) return;
            try
            {
                SavingsManager.Instance.EnsureLoaded();
                SavingsManager.Instance.AddGoal(details);
            }
            catch (Exception ex)
            {
                SetMessage(TxtGoalValidation, Loc.Format("Str_Proj_CouldntSave", ex.Message), true);
                return;
            }
            CloseOverlay();
            ShowDone(Loc.Format("Str_CalcUi_GoalCreated", details.Name.Trim(), details.TargetAmount.ToMoney()), false);
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e) => ExportHelper.ShowMenu((Button)sender, BuildExport);

        private ExportDocument BuildExport()
        {
            var doc = new ExportDocument { Title = _calc?.Name ?? Loc.Get("Str_CalcUi_ExpCalculator"), Subtitle = $"{Fmt.Date(DateTime.Today)} · {Loc.Get(Units.Imperial ? "Str_CalcUi_ExpImperial" : "Str_CalcUi_ExpMetric")}", Portrait = true };
            if (_calc == null) return doc;
            var values = Values;
            var inputs = doc.AddSection(Loc.Get("Str_CalcUi_ExpInputs"));
            foreach (var input in _calc.Inputs.Where(i => i.IsVisible(values)))
            {
                string text;
                if (input.Qty == Qty.Toggle) text = values.On(input.Key) ? Loc.Get("Str_CalcUi_Yes") : Loc.Get("Str_CalcUi_No");
                else if (input.Qty == Qty.Choice) text = input.Choices[Math.Max(0, Math.Min(input.Choices.Length - 1, values.Choice(input.Key)))];
                else text = Units.Format(values[input.Key], input.Qty);
                inputs.AddFact(input.Label, text);
            }

            var o = _output ?? _calc.Compute(values);
            var results = doc.AddSection(Loc.Get("Str_CalcUi_ExpResults"));
            foreach (var line in o.Lines)
                results.AddFact(line.Label, string.IsNullOrEmpty(line.Note) ? line.Text : $"{line.Text} ({line.Note})");
            if (!string.IsNullOrEmpty(o.Summary) || !string.IsNullOrEmpty(o.Warning))
            {
                var notes = doc.AddSection(Loc.Get("Str_ProjQuote_Notes"));
                if (!string.IsNullOrEmpty(o.Summary)) notes.AddText(o.Summary);
                if (!string.IsNullOrEmpty(o.Warning)) notes.AddText(o.Warning);
            }
            if (o.ProjectLines.Count > 0)
            {
                var items = doc.AddSection(Loc.Get("Str_ProjQuote_Items"));
                items.AddColumn(Loc.Get("Str_Proj_Item"), ExportKind.Text, 3).AddColumn(Loc.Get("Str_Proj_Qty"), ExportKind.Number, 0.8).AddColumn(Loc.Get("Str_Proj_Unit"), ExportKind.Text, 0.8)
                     .AddColumn(Loc.Get("Str_Proj_UnitCost"), ExportKind.Money, 1.2).AddColumn(Loc.Get("Str_Proj_Amount"), ExportKind.Money, 1.3);
                foreach (var l in o.ProjectLines) items.AddRow(l.Description, (decimal)l.Quantity, l.Unit, l.UnitCost, l.Total);
                items.Totals = new object[] { Loc.Get("Str_Proj_ExpTotal"), null, null, null, o.ProjectLines.Sum(l => l.Total) };
            }
            return doc;
        }
    }
}
