using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>The construction budget page. Every change is saved as it is made.</summary>
public partial class ConstructionCalculatorView : UserControl
{
    private readonly ConstructionStore _store;
    private readonly Stack<IReadOnlyList<Element>> _undo = new();
    private Project _project = null!;
    private bool _ready;

    // the stairs being set up and drawn: one step, how many, and the pieces still to draw
    private (double Tread, double Riser, double Width, int Steps, int Breaks) _step = (0.28, 0.18, 1, 14, 1);
    private readonly Queue<(ElementKind Kind, int Steps)> _pieces = new();
    private int _pieceCount;
    private double _height;
    private readonly bool _imperial;   // pages are made anew each time they are opened, so a change in Settings is picked up

    public ConstructionCalculatorView() : this(ConstructionStore.Instance, Units.IsImperial) { }

    public ConstructionCalculatorView(ConstructionStore store, bool imperial)
    {
        InitializeComponent();
        _store = store;
        _imperial = imperial;
        Plan.Imperial = imperial;
        Plan.Template = NewElement;
        Plan.Changed += Drawn;
        Plan.SelectionChanged += ShowSelected;
        Plan.Status += text => TxtHint.Text = text;
        Loaded += (_, _) => _store.Reloaded += OnReloaded;
        Unloaded += (_, _) => _store.Reloaded -= OnReloaded;
        _ready = true;
        Open(null);
    }

    private void OnReloaded(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() => Open(null));

    private (string Unit, decimal Factor) In(string metric) => Units.Show(metric, _imperial);

    private string Amount(double value, string metric) => $"{((decimal)value * In(metric).Factor).ToString("0.##", CultureInfo.CurrentUICulture)} {In(metric).Unit}";

    private Element NewElement(ElementKind kind)
    {
        string id = Guid.NewGuid().ToString("N");
        return kind switch
        {
            ElementKind.Stairs => new(id, kind, [], false, 1, _step.Width, "concrete", 1, 0, 1,
                Tread: _step.Tread, Riser: _step.Riser, Steps: _pieces.Count > 0 ? _pieces.Peek().Steps : _step.Steps, Base: _height),
            ElementKind.Landing => new(id, kind, [], true, Stairs.Slab, 0.15, "concrete", 1, 0, 1, Base: _height),
            ElementKind.Floor => new(id, kind, [], true, 0.1, 0.15, "concrete", 0, 0, 1),
            _ => new(id, kind, [], false, 2.4, 0.15, "chb", 2, 2, 0),
        };
    }

    // ============================================================ stairs, piece by piece

    /// <summary>A change made on the drawing. While stairs are being drawn, a new piece moves on to the next one.</summary>
    private void Drawn(IReadOnlyList<Element> elements)
    {
        bool added = elements.Count > _project.Elements.Count;
        Apply(elements);
        if (!added || _pieces.Count == 0 || _project.Elements.Count != elements.Count) return;
        _height = Stairs.Top(_project.Elements[^1]);
        _pieces.Dequeue();
        // not while the drawing is still handling this click
        Dispatcher.BeginInvoke(NextPiece);
    }

    private void NextPiece()
    {
        if (_pieces.Count == 0)
        {
            ToolSelect.IsChecked = true;
            return;
        }
        Plan.Tool = _pieces.Peek().Kind == ElementKind.Stairs ? PlanTool.Stairs : PlanTool.Landing;
        Plan.Focus();
        ShowSelected();
        ShowHint();
    }

    private void StartStairs()
    {
        if (_step.Steps < _step.Breaks + 1)
        {
            TxtHint.Text = Loc.T("Str_Build_TooFewSteps");
            return;
        }
        _pieces.Clear();
        int flights = _step.Breaks + 1;
        for (int i = 0; i < flights; i++)
        {
            _pieces.Enqueue((ElementKind.Stairs, _step.Steps / flights + (i < _step.Steps % flights ? 1 : 0)));
            if (i < _step.Breaks) _pieces.Enqueue((ElementKind.Landing, 0));
        }
        _pieceCount = _pieces.Count;
        _height = 0;
        NextPiece();
    }

    /// <summary>The card where one step is described, before drawing.</summary>
    private void ShowSetup()
    {
        var (heightUnit, heightFactor) = _imperial ? ("ft", (double)Units.FeetPerMetre) : ("m", 1d);
        var (stepUnit, stepFactor) = _imperial ? ("in", (double)Units.InchesPerMetre) : ("cm", 100d);
        if (_pieces.Count > 0)
        {
            var (kind, steps) = _pieces.Peek();
            TxtSelected.Text = Loc.F("Str_Build_Piece", _pieceCount - _pieces.Count + 1, _pieceCount);
            Info(kind == ElementKind.Stairs ? Loc.F("Str_Build_DrawFlight", steps) : Loc.T("Str_Build_DrawBreak"), "TextPrimary");
            return;
        }
        TxtSelected.Text = Loc.T("Str_Build_OneStep");
        var area = new StackPanel();
        void Areas()
        {
            area.Children.Clear();
            var step = NewElement(ElementKind.Stairs) with { Steps = 1 };
            double one = Stairs.Treads(step), counter = Stairs.Risers(step);
            Row(area, Loc.T("Str_Build_Footprint"), Amount(one, "m²"), Loc.F("Str_Build_AllSteps", _step.Steps, Amount(one * _step.Steps, "m²")), strong: false);
            Row(area, Loc.T("Str_Build_Counter"), Amount(counter, "m²"), Loc.F("Str_Build_AllSteps", _step.Steps, Amount(counter * _step.Steps, "m²")), strong: false);
        }
        void Field(string label, double value, Action<double> take)
        {
            Label(label);
            var box = new TextBox { Text = value.ToString("0.##", CultureInfo.CurrentCulture) };
            box.TextChanged += (_, _) =>
            {
                if (!double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double v) || v < 0) return;
                take(v);
                Areas();
            };
            Properties.Children.Add(box);
        }
        Field(Loc.F("Str_Build_TreadField", stepUnit), _step.Tread * stepFactor, v => _step.Tread = Math.Clamp(v / stepFactor, 0.1, 1));
        Field(Loc.F("Str_Build_RiserField", stepUnit), _step.Riser * stepFactor, v => _step.Riser = Math.Clamp(v / stepFactor, 0.05, 0.4));
        Field(Loc.F("Str_Build_Width", heightUnit), _step.Width * heightFactor, v => _step.Width = Math.Clamp(v / heightFactor, 0.3, 5));
        Properties.Children.Add(area);
        Field(Loc.T("Str_Build_HowManySteps"), _step.Steps, v => _step.Steps = (int)Math.Clamp(v, 1, Stairs.MaxSteps));
        Field(Loc.T("Str_Build_HowManyBreaks"), _step.Breaks, v => _step.Breaks = (int)Math.Min(v, 10));
        Areas();
        var start = new Button { Content = Loc.T("Str_Build_StartDrawing"), Margin = new Thickness(0, 14, 0, 0) };
        start.SetResourceReference(StyleProperty, "AccentPrimaryButtonStyle");
        start.Click += (_, _) => StartStairs();
        Properties.Children.Add(start);
    }

    private void Info(string text, string brush)
    {
        var line = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        line.SetResourceReference(TextBlock.ForegroundProperty, brush);
        Properties.Children.Add(line);
    }

    private static Project Empty(string name) => new(Guid.NewGuid().ToString("N"), name, []);

    // ============================================================ projects

    private void Open(string? id)
    {
        _project = _store.Projects.FirstOrDefault(p => p.Id == id) ?? _store.Projects.FirstOrDefault() ?? Empty(Loc.T("Str_Build_FirstProject"));
        _undo.Clear();
        _pieces.Clear();
        ShowProjects();
        Plan.Load(_project.Elements, fit: true);
        Stage.Show(_project.Elements, frame: true);
        ShowSelected();
        ShowBudget();
        ShowPrices();
        ShowHint();
        var problem = _store.LoadError != null ? Loc.T(_store.LoadError) : _store.Recovery != null ? Loc.T("Str_Build_Recovered") : null;
        if (problem != null) TxtHint.Text = problem;
    }

    private void ShowProjects()
    {
        _ready = false;
        CmbProject.Items.Clear();
        var list = _store.Projects.Any(p => p.Id == _project.Id) ? _store.Projects : _store.Projects.Append(_project).ToList();
        foreach (var p in list) CmbProject.Items.Add(new ComboBoxItem { Tag = p.Id, Content = p.Name });
        CmbProject.SelectedItem = CmbProject.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == _project.Id);
        TxtName.Text = _project.Name;
        BtnUndo.IsEnabled = _undo.Count > 0;
        _ready = true;
    }

    private void Project_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && CmbProject.SelectedItem is ComboBoxItem { Tag: string id } && id != _project.Id) Open(id);
    }

    private void Name_LostFocus(object sender, RoutedEventArgs e)
    {
        if (TxtName.Text.Trim() == _project.Name) return;
        if (Save(_project with { Name = TxtName.Text.Trim() })) ShowProjects();
        else TxtName.Text = _project.Name;
    }

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        var project = Empty(Loc.F("Str_Build_ProjectNumber", _store.Projects.Count + 1));
        if (Save(project)) Open(project.Id);
    }

    private void DeleteProject_Click(object sender, RoutedEventArgs e)
    {
        if (_store.Projects.All(p => p.Id != _project.Id) || Window.GetWindow(this) is not MainWindow window) return;
        window.ShowModalCard(close => new ConfirmDialogView(Loc.T("Str_Build_DeleteTitle"), Loc.F("Str_Build_DeleteText", _project.Name),
            Loc.T("Str_Build_DeleteProject"), danger: true, () =>
            {
                if (_store.Delete(_project.Id) is { } problem) TxtHint.Text = Loc.T(problem);
                else Open(null);
            }, close));
    }

    private bool Save(Project project)
    {
        if (_store.Save(project) is { } problem)
        {
            TxtHint.Text = Loc.T(problem);
            return false;
        }
        _project = _store.Projects.First(p => p.Id == project.Id);
        return true;
    }

    // ============================================================ the drawing

    private void Apply(IReadOnlyList<Element> elements)
    {
        var before = _project.Elements;
        bool first = _store.Projects.All(p => p.Id != _project.Id);
        if (!Save(_project with { Elements = elements })) return;
        _undo.Push(before);
        BtnUndo.IsEnabled = true;
        if (first) ShowProjects();
        Refresh();
        ShowHint();
    }

    private void Refresh()
    {
        Plan.Load(_project.Elements, fit: false);
        Stage.Show(_project.Elements, frame: false);
        ShowSelected();
        ShowBudget();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_undo.Count == 0 || !Save(_project with { Elements = _undo.Peek() })) return;
        _undo.Pop();
        if (_pieces.Count > 0) ToolSelect.IsChecked = true;   // the stairs being drawn are dropped
        BtnUndo.IsEnabled = _undo.Count > 0;
        Refresh();
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        bool plan = TabPlan.IsChecked == true;
        Plan.Visibility = plan ? Visibility.Visible : Visibility.Collapsed;
        Tools.Visibility = plan ? Visibility.Visible : Visibility.Collapsed;
        Stage.Visibility = Tab3D.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PricesPane.Visibility = TabPrices.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (Tab3D.IsChecked == true) Stage.Show(_project.Elements, frame: true);
        ShowHint();
    }

    private void Tool_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _pieces.Clear();
        // stairs are drawn only after the step has been described
        Plan.Tool = sender == ToolWall ? PlanTool.Wall : sender == ToolRoom ? PlanTool.Room : sender == ToolFloor ? PlanTool.Floor : PlanTool.Select;
        Plan.Focus();
        ShowSelected();
        ShowHint();
    }

    private void ShowHint()
        => TxtHint.Text = TabPrices.IsChecked == true ? ""
            : Loc.T(Tab3D.IsChecked == true ? "Str_Build_Hint3D"
                : Plan.Tool switch
                {
                    PlanTool.Wall => "Str_Build_HintWall",
                    PlanTool.Room => "Str_Build_HintRoom",
                    PlanTool.Floor => "Str_Build_HintFloor",
                    PlanTool.Stairs => "Str_Build_HintStairs",
                    PlanTool.Landing => "Str_Build_HintFloor",
                    _ => "Str_Build_HintSelect",
                });

    // ============================================================ the selected wall or floor

    private void ShowSelected()
    {
        Properties.Children.Clear();
        var element = _project.Elements.FirstOrDefault(e => e.Id == Plan.SelectedId);
        bool setup = element == null && ToolStairs.IsChecked == true;
        SelectedCard.Visibility = element == null && !setup ? Visibility.Collapsed : Visibility.Visible;
        if (setup) ShowSetup();
        if (element == null) return;

        if (element.Kind is ElementKind.Stairs or ElementKind.Landing)
        {
            ShowStairs(element);
            return;
        }

        bool wall = element.Kind == ElementKind.Wall;
        TxtSelected.Text = wall
            ? Loc.F("Str_Build_WallTitle", Amount(Construction.Length(element), "m"), Amount(Construction.NetArea(element), "m²"))
            : Loc.F("Str_Build_FloorTitle", Amount(Construction.NetArea(element), "m²"));

        // wall heights in feet, thicknesses in inches
        var (heightUnit, heightFactor) = _imperial ? ("ft", (double)Units.FeetPerMetre) : ("m", 1d);
        var (thinUnit, thinFactor) = _imperial ? ("in", (double)Units.InchesPerMetre) : ("m", 1d);

        void Change(Element next) => Replace(element, next);

        if (wall)
        {
            Choice("Str_Build_Material", element.Core, [("chb", "Str_Build_Work_chb"), ("brick", "Str_Build_Work_brick"), ("drywall", "Str_Build_Work_drywall"), ("", "Str_Build_None")],
                v => Change(element with { Core = v }));
            Measure(Loc.F("Str_Build_Height", heightUnit), element.Height * heightFactor, v => Change(element with { Height = v / heightFactor }));
            Measure(Loc.F("Str_Build_Thickness", thinUnit), element.Thickness * thinFactor, v => Change(element with { Thickness = v / thinFactor }));
        }
        else
        {
            Choice("Str_Build_Material", element.Core, [("concrete", "Str_Build_Work_concrete"), ("", "Str_Build_None")], v => Change(element with { Core = v }));
            Measure(Loc.F("Str_Build_Slab", thinUnit), element.Height * thinFactor, v => Change(element with { Height = v / thinFactor }));
        }

        (string, string)[] faces = wall
            ? [("0", "Str_Build_None"), ("1", "Str_Build_OneSide"), ("2", "Str_Build_TwoSides")]
            : [("0", "Str_Build_None"), ("1", "Str_Build_Yes")];
        Choice("Str_Build_Work_plaster", element.Plaster.ToString(), faces, v => Change(element with { Plaster = int.Parse(v) }));
        Choice("Str_Build_Work_paint", element.Paint.ToString(), faces, v => Change(element with { Paint = int.Parse(v) }));
        Choice("Str_Build_Work_tile", element.Tile.ToString(), faces, v => Change(element with { Tile = int.Parse(v) }));
        if (wall)
        {
            var preset = Construction.Presets.FirstOrDefault(p => (p.Doors, p.Windows, p.Wide, p.Tall) == (element.Doors, element.Windows, element.Wide, element.Tall));
            var presets = Construction.Presets.Select(p => (p.Key, $"Str_Build_Preset_{p.Key}")).ToList();
            if (preset == null) presets.Add(("Own", "Str_Build_Preset_Own"));
            Choice("Str_Build_Preset", preset?.Key ?? "Own", [.. presets], v =>
            {
                if (Construction.Presets.FirstOrDefault(p => p.Key == v) is { } p)
                    Change(element with { Doors = p.Doors, Windows = p.Windows, Wide = p.Wide, Tall = p.Tall });
            });
            string Size(double width, double height) => $"{Amount(width, "m")} × {Amount(height, "m")}";
            Measure(Loc.F("Str_Build_Doors", Size(Construction.DoorWidth, Construction.DoorHeight)), element.Doors, v => Change(element with { Doors = (int)Math.Min(v, 100) }));
            Measure(Loc.F("Str_Build_Windows", Size(Construction.WindowWidth, Construction.WindowHeight)), element.Windows, v => Change(element with { Windows = (int)Math.Min(v, 100) }));
            Measure(Loc.F("Str_Build_WideWindows", Size(Construction.WideWidth, Construction.WindowHeight)), element.Wide, v => Change(element with { Wide = (int)Math.Min(v, 100) }));
            Measure(Loc.F("Str_Build_TallWindows", Amount(Construction.TallWidth, "m")), element.Tall, v => Change(element with { Tall = (int)Math.Min(v, 100) }));
        }
        DeleteButton();
    }

    private void Replace(Element element, Element next)
    {
        if (Construction.Sanitize(next) is { } safe && safe != element)
            Apply(_project.Elements.Select(x => x.Id == safe.Id ? safe : x).ToList());
    }

    /// <summary>A flight or a break.</summary>
    private void ShowStairs(Element element)
    {
        var (heightUnit, heightFactor) = _imperial ? ("ft", (double)Units.FeetPerMetre) : ("m", 1d);
        var (stepUnit, stepFactor) = _imperial ? ("in", (double)Units.InchesPerMetre) : ("cm", 100d);
        bool flight = element.Kind == ElementKind.Stairs;
        TxtSelected.Text = flight
            ? Loc.F("Str_Build_FlightTitle", element.Steps, Amount(Stairs.Run(element), "m"))
            : Loc.F("Str_Build_BreakTitle", Amount(Construction.Area(element.Points), "m²"));
        if (flight)
        {
            Info(Loc.F("Str_Build_FlightAreas", Amount(Stairs.Treads(element), "m²"), Amount(Stairs.Risers(element), "m²")), "TextPrimary");
            if (element.Tread < Stairs.MinTread - 0.001 || element.Riser > Stairs.MaxRiser + 0.001) Info(Loc.T("Str_Build_StairsSteep"), "StatusWarningFg");
            Measure(Loc.T("Str_Build_HowManySteps"), element.Steps, v => Replace(element, element with { Steps = (int)Math.Clamp(v, 1, Stairs.MaxSteps) }));
            Measure(Loc.F("Str_Build_TreadField", stepUnit), element.Tread * stepFactor, v => Replace(element, element with { Tread = v / stepFactor }));
            Measure(Loc.F("Str_Build_RiserField", stepUnit), element.Riser * stepFactor, v => Replace(element, element with { Riser = v / stepFactor }));
            Measure(Loc.F("Str_Build_Width", heightUnit), element.Thickness * heightFactor, v => Replace(element, element with { Thickness = v / heightFactor }));
        }
        Measure(Loc.F(flight ? "Str_Build_FootAt" : "Str_Build_BreakAt", heightUnit), element.Base * heightFactor, v => Replace(element, element with { Base = v / heightFactor }));
        Choice("Str_Build_Material", element.Core, [("concrete", "Str_Build_Work_concrete"), ("", "Str_Build_None")], v => Replace(element, element with { Core = v }));
        (string, string)[] yes = [("0", "Str_Build_None"), ("1", "Str_Build_Yes")];
        Choice("Str_Build_StairsTile", element.Tile.ToString(), yes, v => Replace(element, element with { Tile = int.Parse(v) }));
        Choice("Str_Build_StairsPlaster", element.Plaster.ToString(), yes, v => Replace(element, element with { Plaster = int.Parse(v) }));
        Choice("Str_Build_StairsPaint", element.Paint.ToString(), yes, v => Replace(element, element with { Paint = int.Parse(v) }));
        DeleteButton();
    }

    private void DeleteButton()
    {
        var delete = new Button { Content = Loc.T("Str_Build_Delete"), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        delete.SetResourceReference(StyleProperty, "DangerButtonStyle");
        delete.Click += (_, _) => Plan.Delete();
        Properties.Children.Add(delete);
    }

    private void Label(string text)
    {
        var label = new TextBlock { Text = text, Margin = new Thickness(0, 10, 0, 4) };
        label.SetResourceReference(StyleProperty, "FieldLabel");
        Properties.Children.Add(label);
    }

    private void Choice(string labelKey, string value, (string Tag, string Key)[] options, Action<string> changed)
    {
        Label(Loc.T(labelKey));
        var combo = new ComboBox();
        foreach (var (tag, key) in options) combo.Items.Add(new ComboBoxItem { Tag = tag, Content = Loc.T(key) });
        combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == value);
        combo.SelectionChanged += (_, _) =>
        {
            string tag = (string)((ComboBoxItem)combo.SelectedItem).Tag;
            Dispatcher.BeginInvoke(() => changed(tag));   // the card is rebuilt: not while the box is still changing
        };
        Properties.Children.Add(combo);
    }

    private void Measure(string label, double value, Action<double> changed)
    {
        Label(label);
        string Shown() => value.ToString("0.###", CultureInfo.CurrentCulture);
        var box = new TextBox { Text = Shown() };
        void Take()
        {
            if (box.Text == Shown()) return;
            if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double v) && v >= 0) Dispatcher.BeginInvoke(() => changed(v));
            else box.Text = Shown();
        }
        box.LostFocus += (_, _) => Take();
        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Take(); };
        Properties.Children.Add(box);
    }

    // ============================================================ budget and prices

    private static string Money(decimal v) => Preferences.CurrencySymbol + v.ToString("N2", CultureInfo.CurrentUICulture);

    private void ShowBudget()
    {
        var estimate = Construction.Estimate(_project.Elements, _store.Setting);
        TxtTotal.Text = Money(estimate.Total);
        TxtAreas.Text = Loc.F("Str_Build_Areas", Amount((double)estimate.WallArea, "m²"), Amount((double)estimate.FloorArea, "m²"));
        var flights = _project.Elements.Where(e => e.Kind == ElementKind.Stairs).ToList();
        if (flights.Count > 0)
            TxtAreas.Text += "\n" + Loc.F("Str_Build_StairAreas", Amount(flights.Sum(Stairs.Treads), "m²"), Amount(flights.Sum(Stairs.Risers), "m²"),
                Amount(_project.Elements.Where(e => e.Kind == ElementKind.Landing).Sum(Construction.NetArea), "m²"));
        TxtWarning.Text = estimate.Unpriced > 0 ? Loc.F("Str_Build_Unpriced", estimate.Unpriced) : "";
        TxtWarning.Visibility = estimate.Unpriced > 0 ? Visibility.Visible : Visibility.Collapsed;
        Budget.Children.Clear();
        Group("Str_Build_Materials", estimate.MaterialCost, estimate.Materials, n => Loc.T($"Str_Build_Item_{n.Item}"));
        Group("Str_Build_Labor", estimate.LaborCost, estimate.Labor, n => Loc.T($"Str_Build_Work_{n.Item}"));
    }

    private void Group(string titleKey, decimal total, IReadOnlyList<Need> needs, Func<Need, string> name)
    {
        if (needs.Count == 0) return;
        var divider = new Border { Height = 1, Margin = new Thickness(0, 14, 0, 0) };
        divider.SetResourceReference(Border.BackgroundProperty, "CardBorder");
        Budget.Children.Add(divider);
        Row(Budget, Loc.T(titleKey), Money(total), null, strong: true);
        foreach (var n in needs)
        {
            string detail = $"{(n.Quantity * In(n.Unit).Factor).ToString("#,0.##", CultureInfo.CurrentUICulture)} {Unit(In(n.Unit).Unit)}";
            if (n.Tiles > 0) detail = Loc.F("Str_Build_TileDetail", n.Tiles.ToString("0"), detail);
            Row(Budget, name(n), n.Price > 0 ? Money(n.Cost) : "—", detail, strong: false);
        }
    }

    private static string Unit(string unit) => unit is "pcs" or "bag" or "sheet" or "box" ? Loc.T($"Str_Build_Unit_{unit}") : unit;

    private static void Row(Panel into, string name, string value, string? detail, bool strong)
    {
        var right = new TextBlock { Text = value, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        right.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        var left = new StackPanel();
        var title = new TextBlock { Text = name, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        left.Children.Add(title);
        if (detail != null)
        {
            var small = new TextBlock { Text = detail, FontSize = 11 };
            small.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            left.Children.Add(small);
        }
        DockPanel.SetDock(right, Dock.Right);
        var line = new DockPanel { Margin = new Thickness(0, strong ? 16 : 8, 0, 0) };
        line.Children.Add(right);
        line.Children.Add(left);
        into.Children.Add(line);
    }

    private void ShowPrices()
    {
        Prices.Children.Clear();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new StackPanel();
        var right = new StackPanel();
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        Prices.Children.Add(grid);

        foreach (var (where, key) in new[] { ("floor", "Str_Build_TileFloor"), ("wall", "Str_Build_TileWall") })
        {
            var card = Section(left, key);
            var tile = Construction.TileOf(where, _store.Setting);
            var (unit, factor) = _imperial ? ("in", Units.InchesPerMetre / 100) : ("cm", 1m);
            PriceRow(card, Loc.F("Str_Build_TileWidth", unit), $"tile:{where}:width", tile.Width, factor);
            PriceRow(card, Loc.F("Str_Build_TileLength", unit), $"tile:{where}:length", tile.Length, factor);
            PriceRow(card, Loc.T("Str_Build_TileBox"), $"tile:{where}:box", tile.PerBox, 1);
            PriceRow(card, Loc.F("Str_Build_TilePrice", Preferences.CurrencySymbol), $"tile:{where}:price", 0, 1);
            PriceRow(card, Loc.T("Str_Build_TileCuts"), $"tile:{where}:cuts", tile.Cuts, 1);
        }

        var openings = Section(right, "Str_Build_SectionOpenings");
        foreach (var item in new[] { "door", "window", "windowwide", "windowtall" })
            PriceRow(openings, $"{Loc.T($"Str_Build_Item_{item}")}  ({Preferences.CurrencySymbol} / {Unit("pcs")})", $"price:{item}", 0, 1);

        foreach (var (key, items) in new[]
        {
            ("Str_Build_SectionStructure", new[] { "brick", "chb", "cement", "sand", "gravel", "water" }),
            ("Str_Build_SectionDrywall", ["sheet", "stud", "track", "screw", "compound"]),
            ("Str_Build_SectionFinishes", ["paint", "sealer", "adhesive", "grout"]),
        })
        {
            var card = Section(left, key);
            foreach (var item in items)
            {
                var (unit, factor) = In(Construction.UnitOf(item));
                PriceRow(card, $"{Loc.T($"Str_Build_Item_{item}")}  ({Preferences.CurrencySymbol} / {Unit(unit)})", $"price:{item}", 0, 1 / factor);
            }
        }

        var labor = Section(right, "Str_Build_PriceLabor");
        foreach (var work in Construction.Works)
        {
            var per = In(Construction.LaborUnit(work));
            PriceRow(labor, $"{Loc.T($"Str_Build_Work_{work}")}  ({Preferences.CurrencySymbol} / {per.Unit})", $"labor:{work}", 0, 1 / per.Factor);
        }

        var recipes = Section(right, "Str_Build_PriceRecipes");
        PriceRow(recipes, Loc.T("Str_Build_Waste"), "waste", 5, 1);
        foreach (var group in Construction.Recipes.GroupBy(r => r.Work))
        {
            var per = In(Construction.LaborUnit(group.Key));
            var divider = new Border { Height = 1, Margin = new Thickness(0, 14, 0, 0) };
            divider.SetResourceReference(Border.BackgroundProperty, "CardBorder");
            recipes.Children.Add(divider);
            Heading(recipes, $"{Loc.T($"Str_Build_Work_{group.Key}")}  (/ {per.Unit})", 12);
            foreach (var (work, item, amount) in group)
            {
                var of = In(Construction.UnitOf(item));
                PriceRow(recipes, $"{Loc.T($"Str_Build_Item_{item}")}  ({Unit(of.Unit)})", $"per:{work}:{item}", amount, of.Factor / per.Factor);
            }
        }
    }

    /// <summary>A bordered block of the price list with its title.</summary>
    private StackPanel Section(Panel into, string titleKey)
    {
        var content = new StackPanel();
        Heading(content, Loc.T(titleKey), 14);
        var box = new Border { Child = content, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 12) };
        box.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        box.SetResourceReference(Border.BackgroundProperty, "RowBg");
        into.Children.Add(box);
        return content;
    }

    private static void Heading(Panel into, string title, double size)
    {
        var text = new TextBlock { Text = title, FontSize = size, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, size < 14 ? 10 : 0, 0, 4), TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        into.Children.Add(text);
    }

    /// <param name="factor">What the stored (metric) value is multiplied by to be shown.</param>
    private void PriceRow(Panel into, string label, string key, decimal fallback, decimal factor)
    {
        string Shown() => (_store.Setting(key) ?? fallback) * factor is var v && v == 0 ? "" : v.ToString("0.####", CultureInfo.CurrentCulture);
        var box = new TextBox { Width = 100, Margin = new Thickness(8, 0, 0, 0), Text = Shown() };
        box.LostFocus += (_, _) =>
        {
            if (box.Text == Shown()) return;
            string typed = box.Text.Trim();
            decimal? value = typed.Length == 0 ? null : decimal.TryParse(typed, NumberStyles.Number, CultureInfo.CurrentCulture, out var v) ? v : -1;
            if (_store.Set(key, value >= 0 ? value / factor : value) is { } problem) TxtHint.Text = Loc.T(problem);
            box.Text = Shown();
            ShowBudget();
        };
        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        DockPanel.SetDock(box, Dock.Right);
        var line = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        line.Children.Add(box);
        line.Children.Add(name);
        into.Children.Add(line);
    }
}
