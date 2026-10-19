using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Services;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Interaction logic for ProjectsView.xaml
    ///
    /// The Project Estimator: saved projects, each a list of material / labor /
    /// equipment / other lines (typed here or added from the Calculators page),
    /// plus delivery, contingency, discount and tax -> total project cost.
    /// Exports an estimate (Export menu) or a quotation PDF.
    /// </summary>
    public partial class ProjectsView : UserControl
    {
        private static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xEF, 0x44, 0x44));
        private static readonly string[] CommonUnits = { "pc", "box", "bag", "m²", "m³", "m", "ft²", "yd³", "ft", "kg", "L", "gal", "can", "sheet", "roll", "day", "man-day", "hour", "trip", "lot" };

        private readonly ProjectManager _projects = ProjectManager.Instance;
        private Project _editingProject;
        private ProjectLine _editingLine;
        private object _pendingDelete;   // Project or List<ProjectLine>
        private bool _creatingProject;

        public ProjectsView()
        {
            InitializeComponent();

            GridMenu.Attach(DataGridLines, _ => new Control[]
            {
                GridMenu.FromButton(Loc.Get("Str_Common_Edit"), "PencilOutline", BtnEditLine),
                GridMenu.FromButton(Loc.Get("Str_Common_Delete"), "DeleteOutline", BtnDeleteLine, "Del")
            });
            CmbLineCategory.ItemsSource = ProjectLineCategories.All;
            CmbLineUnit.ItemsSource = CommonUnits;
            CmbLineUnit.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(LineEditor_Changed));
            Loaded += (s, e) => Reload(ToolsNavigation.PendingProjectId > 0 ? _projects.Find(ToolsNavigation.PendingProjectId) : null);
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        // ================================================================ load

        private Project Selected => ListProjects.SelectedItem as Project;

        private void Reload(Project select = null)
        {
            ToolsNavigation.PendingProjectId = 0;
            try
            {
                _projects.EnsureLoaded();
            }
            catch (Exception ex)
            {
                TxtHeaderHint.Text = Loc.Format("Str_Proj_ReadFailed", ex.Message);
            }
            var previous = select ?? Selected;
            var list = _projects.Projects.OrderByDescending(p => p.UpdatedAt).ThenByDescending(p => p.Id).ToList();
            ListProjects.ItemsSource = list;
            ListProjects.SelectedItem = list.Contains(previous) ? previous : list.FirstOrDefault();
            TxtNoProjects.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowSelected();
        }

        private void ListProjects_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelected();

        private void ShowSelected()
        {
            var p = Selected;
            bool has = p != null;
            BtnEditProject.IsEnabled = has;
            BtnDuplicateProject.IsEnabled = has;
            BtnDeleteProject.IsEnabled = has;
            BtnAddLine.IsEnabled = has;
            BtnQuotePdf.IsEnabled = has && p.Lines.Count > 0;
            BtnProjectGoal.IsEnabled = has && p.GrandTotal > 0m;

            if (!has)
            {
                TxtProjectName.Text = Loc.Get("Str_Proj_NoneSelected");
                TxtProjectInfo.Text = string.Empty;
                TxtLineCount.Text = "0";
                DataGridLines.ItemsSource = null;
                foreach (var t in new[] { TxtSumMaterials, TxtSumLabor, TxtSumEquipment, TxtSumOther, TxtSumSubtotal, TxtSumDelivery, TxtSumContingency, TxtSumDiscount, TxtSumTax })
                    t.Text = "-";
                TxtSumScope.Text = string.Empty;
                TxtGrandTotal.Text = "-";
                TxtGrandSub.Text = string.Empty;
                TxtEmptyTitle.Text = Loc.Get("Str_Proj_NoProjectsTitle");
                TxtEmptyHint.Text = Loc.Get("Str_Proj_NoProjectsHint");
                EmptyState.Visibility = Visibility.Visible;
                UpdateLineButtons();
                return;
            }

            TxtProjectName.Text = p.Name;
            var info = new List<string> { p.DisplayId };
            if (p.Client.Length > 0) info.Add(p.Client);
            if (p.Location.Length > 0) info.Add(p.Location);
            info.Add(Loc.Format("Str_Proj_Updated", Fmt.Date(p.UpdatedAt)));
            TxtProjectInfo.Text = string.Join(" · ", info);
            TxtLineCount.Text = p.LineCount.ToString(CultureInfo.CurrentCulture);

            var lines = p.Lines.OrderBy(l => l.Category).ThenBy(l => l.Id).ToList();
            var keep = DataGridLines.SelectedItems.Cast<ProjectLine>().ToList();
            DataGridLines.ItemsSource = lines;
            foreach (var l in keep.Where(lines.Contains)) DataGridLines.SelectedItems.Add(l);

            TxtSumScope.Text = p.Name;
            TxtSumMaterials.Text = p.Materials.ToMoney();
            TxtSumLabor.Text = p.Labor.ToMoney();
            TxtSumEquipment.Text = p.Equipment.ToMoney();
            TxtSumOther.Text = p.Other.ToMoney();
            TxtSumSubtotal.Text = p.Subtotal.ToMoney();
            TxtSumDelivery.Text = p.Delivery.ToMoney();
            TxtSumContingency.Text = p.ContingencyPercent > 0m ? $"{p.Contingency.ToMoney()} ({p.ContingencyPercent:0.##}%)" : p.Contingency.ToMoney();
            TxtSumDiscount.Text = p.Discount > 0m ? (-p.Discount).ToMoney() : p.Discount.ToMoney();
            TxtSumTax.Text = p.TaxPercent > 0m ? $"{p.Tax.ToMoney()} ({p.TaxPercent:0.##}%)" : p.Tax.ToMoney();
            TxtGrandTotal.Text = p.GrandTotal.ToMoney();
            TxtGrandSub.Text = p.Lines.Count == 0
                ? Loc.Get("Str_Proj_AddLinesHint")
                : Loc.Format("Str_Proj_GrandSub", p.Materials.ToMoney(), p.Labor.ToMoney()) + (p.Equipment + p.Other > 0m ? Loc.Format("Str_Proj_GrandSubOther", (p.Equipment + p.Other).ToMoney()) : string.Empty)
                  + (p.GrandTotal != p.Subtotal ? Loc.Format("Str_Proj_GrandSubExtras", (p.GrandTotal - p.Subtotal).ToSignedMoney()) : ".");

            if (lines.Count == 0)
            {
                TxtEmptyTitle.Text = Loc.Get("Str_Proj_NoLinesTitle");
                TxtEmptyHint.Text = Loc.Get("Str_Proj_NoLinesHint");
                EmptyState.Visibility = Visibility.Visible;
            }
            else EmptyState.Visibility = Visibility.Collapsed;
            UpdateLineButtons();
        }

        private List<ProjectLine> SelectedLines => DataGridLines.SelectedItems.Cast<ProjectLine>().ToList();

        private void DataGridLines_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateLineButtons();

        private void UpdateLineButtons()
        {
            int n = DataGridLines.SelectedItems.Count;
            BtnEditLine.IsEnabled = Selected != null && n == 1;
            BtnDeleteLine.IsEnabled = Selected != null && n > 0;
        }

        private void DataGridLines_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (DataGridLines.SelectedItem is ProjectLine line && e.OriginalSource is DependencyObject d && FindRow(d) != null)
                OpenLine(line);
        }

        private static DataGridRow FindRow(DependencyObject d)
        {
            while (d != null && !(d is DataGridRow)) d = VisualTreeHelper.GetParent(d);
            return d as DataGridRow;
        }

        private void DataGridLines_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Delete && BtnDeleteLine.IsEnabled) { BtnDeleteLine_Click(sender, e); e.Handled = true; }
        }

        private void BtnOpenCalculators_Click(object sender, RoutedEventArgs e) => ToolsNavigation.Go(ToolsNavigation.Calculators);

        /// <summary>Lets the page's sidebar scroll when the wheel is over the list.</summary>
        private void List_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Handled) return;
            e.Handled = true;
            var parent = ((FrameworkElement)sender).Parent as UIElement;
            parent?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = sender });
        }

        // ================================================================ overlays

        private bool IsOverlayOpen => OverlayScrim.Visibility == Visibility.Visible;

        private void ShowOverlay(FrameworkElement card)
        {
            ProjectEditorCard.Visibility = card == ProjectEditorCard ? Visibility.Visible : Visibility.Collapsed;
            LineEditorCard.Visibility = card == LineEditorCard ? Visibility.Visible : Visibility.Collapsed;
            GoalCard.Visibility = card == GoalCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            OverlayScrim.Visibility = Visibility.Visible;
            GlassBackdrop.Show(OverlayScrim);
        }

        private void CloseOverlay()
        {
            OverlayScrim.Visibility = Visibility.Collapsed;
            GlassBackdrop.Hide(OverlayScrim);
            ProjectEditorCard.Visibility = Visibility.Collapsed;
            LineEditorCard.Visibility = Visibility.Collapsed;
            GoalCard.Visibility = Visibility.Collapsed;
            DeleteConfirmCard.Visibility = Visibility.Collapsed;
            _editingProject = null;
            _editingLine = null;
            _pendingDelete = null;
        }

        private void FocusLater(IInputElement element) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));
        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();
        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void ProjectsView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsOverlayOpen) return;
            if (e.Key == Key.Escape) { CloseOverlay(); e.Handled = true; return; }
            if (e.Key != Key.Enter || Keyboard.FocusedElement is Button) return;

            if (ProjectEditorCard.Visibility == Visibility.Visible && BtnProjConfirm.IsEnabled && !TxtProjNotes.IsKeyboardFocusWithin)
            {
                SaveProject();
                e.Handled = true;
            }
            else if (LineEditorCard.Visibility == Visibility.Visible && BtnLineConfirm.IsEnabled && !CmbLineCategory.IsDropDownOpen && !CmbLineUnit.IsDropDownOpen)
            {
                SaveLine();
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
            var raw = (text ?? string.Empty).Trim().Replace("%", string.Empty);
            if (raw.Length == 0) { value = 0m; return true; }
            return (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                    || decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value)) && value >= 0m;
        }

        private static string AmountText(decimal v) => v == 0m ? string.Empty : v.ToString("0.###", CultureInfo.CurrentCulture);

        // ================================================================ project editor

        private void BtnNewProject_Click(object sender, RoutedEventArgs e) => OpenProject(null);

        private void BtnEditProject_Click(object sender, RoutedEventArgs e)
        {
            if (Selected != null) OpenProject(Selected);
        }

        private void OpenProject(Project p)
        {
            _editingProject = p;
            _creatingProject = p == null;
            TxtProjTitle.Text = _creatingProject ? Loc.Get("Str_Proj_NewProject") : Loc.Get("Str_Proj_EditProject");
            TxtProjSubtitle.Text = _creatingProject
                ? Loc.Get("Str_Proj_NameItHint")
                : $"{p.DisplayId} · {p.LineCount} {Loc.Get("Str_Proj_Lines")} · {p.GrandTotal.ToMoney()}";
            BtnProjConfirm.Content = _creatingProject ? Loc.Get("Str_Proj_Create") : Loc.Get("Str_Proj_Save");
            TxtProjName.Text = p?.Name ?? string.Empty;
            TxtProjClient.Text = p?.Client ?? string.Empty;
            TxtProjLocation.Text = p?.Location ?? string.Empty;
            TxtProjContingency.Text = p == null ? "10" : AmountText(p.ContingencyPercent);
            TxtProjTax.Text = p == null ? string.Empty : AmountText(p.TaxPercent);
            TxtProjDelivery.Text = p == null ? string.Empty : AmountText(p.Delivery);
            TxtProjDiscount.Text = p == null ? string.Empty : AmountText(p.Discount);
            TxtProjNotes.Text = p?.Notes ?? string.Empty;
            ValidateProject();
            ShowOverlay(ProjectEditorCard);
            FocusLater(TxtProjName);
        }

        private void ProjectEditor_Changed(object sender, EventArgs e)
        {
            if (IsLoaded && ProjectEditorCard.Visibility == Visibility.Visible) ValidateProject();
        }

        private Project ValidateProject()
        {
            BtnProjConfirm.IsEnabled = false;
            if (!TryAmount(TxtProjContingency.Text, out var contingency) || !TryAmount(TxtProjTax.Text, out var tax)
                || !TryAmount(TxtProjDelivery.Text, out var delivery) || !TryAmount(TxtProjDiscount.Text, out var discount))
            {
                SetMessage(TxtProjValidation, Loc.Get("Str_Proj_ValPercentAmounts"), true);
                return null;
            }
            var details = new Project
            {
                Name = TxtProjName.Text,
                Client = TxtProjClient.Text,
                Location = TxtProjLocation.Text,
                Notes = TxtProjNotes.Text,
                ContingencyPercent = contingency,
                TaxPercent = tax,
                Delivery = delivery,
                Discount = discount
            };
            var error = _projects.ValidateProject(details);
            if (error != null)
            {
                SetMessage(TxtProjValidation, error, TxtProjName.Text.Trim().Length > 0);
                return null;
            }
            if (_editingProject != null)
            {
                // Preview the new total with the current lines.
                var preview = new Project { Lines = _editingProject.Lines };
                preview.CopyDetailsFrom(details);
                SetMessage(TxtProjValidation, Loc.Format("Str_Proj_TotalPreview", preview.GrandTotal.ToMoney(), _editingProject.GrandTotal.ToMoney()), false);
            }
            else SetMessage(TxtProjValidation, Loc.Get("Str_Proj_ContingencyHint"), false);
            BtnProjConfirm.IsEnabled = true;
            return details;
        }

        private void BtnProjConfirm_Click(object sender, RoutedEventArgs e) => SaveProject();

        private void SaveProject()
        {
            var details = ValidateProject();
            if (details == null) return;
            Project saved;
            try
            {
                if (_editingProject == null) saved = _projects.AddProject(details);
                else { _projects.UpdateProject(_editingProject, details); saved = _editingProject; }
            }
            catch (Exception ex)
            {
                SetMessage(TxtProjValidation, Loc.Format("Str_Proj_CouldntSave", ex.Message), true);
                return;
            }
            bool created = _creatingProject;
            CloseOverlay();
            Reload(saved);
            TxtHeaderHint.Text = created ? Loc.Format("Str_Proj_Created", saved.Name) : Loc.Format("Str_Proj_SavedName", saved.Name);
        }

        private void BtnDuplicateProject_Click(object sender, RoutedEventArgs e)
        {
            if (Selected == null) return;
            try
            {
                var copy = _projects.Duplicate(Selected);
                Reload(copy);
                TxtHeaderHint.Text = Loc.Format("Str_Proj_CopiedTo", copy.Name);
            }
            catch (Exception ex)
            {
                TxtHeaderHint.Text = Loc.Format("Str_Proj_CouldntCopy", ex.Message);
            }
        }

        private void BtnDeleteProject_Click(object sender, RoutedEventArgs e)
        {
            var p = Selected;
            if (p == null) return;
            _pendingDelete = p;
            TxtDeleteTitle.Text = Loc.Get("Str_Proj_RemoveProjectTitle");
            TxtDeleteMessage.Text = Loc.Format(p.LineCount == 1 ? "Str_Proj_RemoveProjectMsgOne" : "Str_Proj_RemoveProjectMsgMany", p.Name, p.LineCount, p.GrandTotal.ToMoney());
            TxtDeleteError.Visibility = Visibility.Collapsed;
            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        // ================================================================ line editor

        private void BtnAddLine_Click(object sender, RoutedEventArgs e) => OpenLine(null);

        private void BtnEditLine_Click(object sender, RoutedEventArgs e)
        {
            if (DataGridLines.SelectedItem is ProjectLine line) OpenLine(line);
        }

        private void OpenLine(ProjectLine line)
        {
            if (Selected == null) return;
            _editingLine = line;
            bool isEdit = line != null;
            TxtLineTitle.Text = isEdit ? Loc.Get("Str_Proj_EditLine") : Loc.Get("Str_Proj_AddLine");
            TxtLineSubtitle.Text = isEdit && line.Source.Length > 0 ? Loc.Format("Str_Proj_FromSource", line.Source, Selected.Name) : Selected.Name;
            BtnLineConfirm.Content = isEdit ? Loc.Get("Str_Proj_Save") : Loc.Get("Str_Proj_Add");
            // Remember the last category used, so labor lines can be typed one after another.
            var category = line?.Category ?? (CmbLineCategory.SelectedItem as ProjectLineCategories.Info)?.Category ?? ProjectLineCategory.Material;
            CmbLineCategory.SelectedItem = ProjectLineCategories.For(category);
            TxtLineDescription.Text = line?.Description ?? string.Empty;
            TxtLineQuantity.Text = isEdit ? line.Quantity.ToString("0.###", CultureInfo.CurrentCulture) : "1";
            CmbLineUnit.Text = line?.Unit ?? DefaultUnit(category);
            TxtLineUnitCost.Text = isEdit ? line.UnitCost.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;
            ValidateLine();
            ShowOverlay(LineEditorCard);
            FocusLater(TxtLineDescription);
        }

        private static string DefaultUnit(ProjectLineCategory c)
            => c == ProjectLineCategory.Labor ? "man-day" : c == ProjectLineCategory.Equipment ? "day" : c == ProjectLineCategory.Other ? "lot" : "pc";

        private void LineEditor_Changed(object sender, EventArgs e)
        {
            if (!IsLoaded || LineEditorCard.Visibility != Visibility.Visible) return;
            // Changing the category of a new line with the default unit picks that category's default unit.
            if (sender == CmbLineCategory && _editingLine == null && CommonUnits.Contains(CmbLineUnit.Text)
                && CmbLineCategory.SelectedItem is ProjectLineCategories.Info info && (CmbLineUnit.Text == "pc" || CmbLineUnit.Text == "man-day" || CmbLineUnit.Text == "day" || CmbLineUnit.Text == "lot"))
                CmbLineUnit.Text = DefaultUnit(info.Category);
            ValidateLine();
        }

        private ProjectLine ValidateLine()
        {
            BtnLineConfirm.IsEnabled = false;
            if (!TryAmount(TxtLineQuantity.Text, out var qty) || !TryAmount(TxtLineUnitCost.Text, out var cost))
            {
                SetMessage(TxtLineValidation, Loc.Get("Str_Proj_ValQtyCost"), true);
                return null;
            }
            var details = new ProjectLine
            {
                Category = (CmbLineCategory.SelectedItem as ProjectLineCategories.Info)?.Category ?? ProjectLineCategory.Material,
                Description = TxtLineDescription.Text,
                Quantity = qty,
                Unit = CmbLineUnit.Text,
                UnitCost = cost,
                Source = _editingLine?.Source ?? string.Empty
            };
            var error = _projects.ValidateLine(details);
            if (error != null)
            {
                SetMessage(TxtLineValidation, error, TxtLineDescription.Text.Trim().Length > 0);
                return null;
            }
            SetMessage(TxtLineValidation, Loc.Format("Str_Proj_LineTotal", details.Total.ToMoney()), false);
            BtnLineConfirm.IsEnabled = true;
            return details;
        }

        private void BtnLineConfirm_Click(object sender, RoutedEventArgs e) => SaveLine();

        private void SaveLine()
        {
            var project = Selected;
            var details = ValidateLine();
            if (details == null || project == null) return;
            ProjectLine saved;
            try
            {
                if (_editingLine == null) saved = _projects.AddLine(project, details);
                else { _projects.UpdateLine(project, _editingLine, details); saved = _editingLine; }
            }
            catch (Exception ex)
            {
                SetMessage(TxtLineValidation, Loc.Format("Str_Proj_CouldntSave", ex.Message), true);
                return;
            }
            CloseOverlay();
            Reload(project);
            DataGridLines.SelectedItems.Clear();
            DataGridLines.SelectedItem = saved;
            if (saved != null) DataGridLines.ScrollIntoView(saved);
        }

        private void BtnDeleteLine_Click(object sender, RoutedEventArgs e)
        {
            var lines = SelectedLines;
            if (Selected == null || lines.Count == 0) return;
            _pendingDelete = lines;
            TxtDeleteTitle.Text = lines.Count == 1 ? Loc.Get("Str_Proj_RemoveLineTitle") : Loc.Format("Str_Proj_RemoveLinesTitle", lines.Count);
            TxtDeleteMessage.Text = lines.Count == 1
                ? Loc.Format("Str_Proj_RemoveLineMsg", lines[0].Description, lines[0].Total.ToMoney(), Selected.Name)
                : Loc.Format("Str_Proj_RemoveLinesMsg", lines.Count, lines.Sum(l => l.Total).ToMoney(), Selected.Name);
            TxtDeleteError.Visibility = Visibility.Collapsed;
            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnConfirmDelete_Click(object sender, RoutedEventArgs e)
        {
            var project = Selected;
            try
            {
                switch (_pendingDelete)
                {
                    case Project p:
                        _projects.DeleteProject(p);
                        CloseOverlay();
                        Reload();
                        TxtHeaderHint.Text = Loc.Format("Str_Proj_Removed", p.Name);
                        return;
                    case List<ProjectLine> lines:
                        _projects.RemoveLines(project, lines);
                        CloseOverlay();
                        Reload(project);
                        return;
                }
            }
            catch (Exception ex)
            {
                TxtDeleteError.Text = Loc.Format("Str_Proj_CouldntRemove", ex.Message);
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }
            CloseOverlay();
        }

        // ================================================================ savings goal

        private void BtnProjectGoal_Click(object sender, RoutedEventArgs e)
        {
            var p = Selected;
            if (p == null) return;
            TxtGoalName.Text = p.Name.Length > SavingsManager.MaxNameLength ? p.Name.Substring(0, SavingsManager.MaxNameLength) : p.Name;
            TxtGoalTarget.Text = p.GrandTotal.ToString("0.##", CultureInfo.CurrentCulture);
            DpGoalDate.SelectedDate = null;
            TxtGoalSubtitle.Text = Loc.Format("Str_Proj_SaveUpFor", p.GrandTotal.ToMoney(), p.Name);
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
            var details = new SavingsGoal { Name = TxtGoalName.Text, Type = SavingsGoalType.House, TargetAmount = target, TargetDate = DpGoalDate.SelectedDate?.Date };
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
            TxtHeaderHint.Text = Loc.Format("Str_Proj_GoalCreated", details.Name.Trim(), details.TargetAmount.ToMoney());
        }

        // ================================================================ export

        private void BtnQuotePdf_Click(object sender, RoutedEventArgs e)
        {
            if (Selected == null) return;
            ExportHelper.SavePdf((FrameworkElement)sender, ProjectQuote.Build(Selected, quotation: true));
        }

        private void BtnExport_Click(object sender, RoutedEventArgs e) => ExportHelper.ShowMenu((Button)sender, BuildExport);

        private ExportDocument BuildExport()
        {
            if (Selected != null) return ProjectQuote.Build(Selected);

            var doc = new ExportDocument { Title = Loc.Get("Str_Proj_ExpProjects"), Subtitle = Fmt.Date(DateTime.Today) };
            var s = doc.AddSection(Loc.Get("Str_Proj_ExpAllProjects"));
            s.AddColumn(Loc.Get("Str_Proj_ExpNo"), ExportKind.Text, 0.8).AddColumn(Loc.Get("Str_Proj_Project"), ExportKind.Text, 2).AddColumn(Loc.Get("Str_Proj_Client"), ExportKind.Text, 1.5)
             .AddColumn(Loc.Get("Str_Proj_ExpLines"), ExportKind.Number, 0.6).AddColumn(Loc.Get("Str_Proj_ExpTotal"), ExportKind.Money, 1.2);
            foreach (var p in _projects.Projects)
                s.AddRow(p.DisplayId, p.Name, p.Client, p.LineCount, p.GrandTotal);
            return doc;
        }
    }
}
