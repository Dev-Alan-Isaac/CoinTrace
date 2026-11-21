using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Services;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;

namespace CoinTrace.WPF.View
{
    /// <summary>One thing a CSV column can fill: a stable key, its label (a language key), whether it is needed, and header names to match automatically.</summary>
    public sealed record CsvField(string Key, string LabelKey, bool Required, params string[] Aliases);

    /// <summary>What an import needs to know: its fields and how to add one row (returns null when added, or why it was skipped).</summary>
    public sealed class CsvImportSpec
    {
        public string TitleKey { get; init; } = string.Empty;
        public string IntroKey { get; init; } = string.Empty;
        public IReadOnlyList<CsvField> Fields { get; init; } = Array.Empty<CsvField>();
        public Func<IReadOnlyDictionary<string, string>, string> ImportRow { get; init; } = _ => "not set up";
        public Action Done { get; init; }
    }

    /// <summary>
    /// Import from a spreadsheet in three steps shown on one card: choose the CSV file, say which column fills which
    /// field (guessed from the headers), import. A row that can't be added is skipped with the reason; nothing is
    /// changed in the file and rows already in the app are never overwritten.
    /// </summary>
    public sealed class CsvImportDialog : UserControl
    {
        private const string NoColumn = "";

        private readonly CsvImportSpec _spec;
        private CsvTable _table;
        private readonly Dictionary<string, ComboBox> _maps = new();
        private readonly StackPanel _mapPanel = new();
        private readonly TextBlock _fileText = new();
        private readonly TextBlock _info = new();
        private readonly TextBox _result = new();
        private readonly Button _import = new();

        private Action _close = () => { };

        /// <summary>Shows the import as an in-app modal over the main window and returns when it is closed.</summary>
        public static void Show(Window owner, CsvImportSpec spec)
        {
            var dialog = new CsvImportDialog(spec);
            double room = (owner?.ActualHeight ?? 760) - 150;
            dialog.Height = Math.Max(420, Math.Min(620, room));

            var session = AppModal.Open(AppModal.Card(dialog, width: 620), onEscape: () => dialog._close());
            if (session != null)
            {
                dialog._close = session.Close;
                session.Wait();
                return;
            }

            // The in-app layer is not available (start-up): fall back to a plain window
            var window = new Window { Width = 640, Height = 720, ShowInTaskbar = false, Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new Border { Padding = new Thickness(20), Child = dialog } };
            window.SetResourceReference(Window.TitleProperty, spec.TitleKey);
            window.SetResourceReference(Window.BackgroundProperty, "ContentBg");
            dialog.Height = double.NaN;
            dialog._close = window.Close;
            window.ShowDialog();
        }

        private CsvImportDialog(CsvImportSpec spec)
        {
            _spec = spec;
            SetResourceReference(FontFamilyProperty, "AppFont");

            var root = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---- top: intro + choose file
            var top = new StackPanel();
            var intro = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
            intro.SetResourceReference(TextBlock.TextProperty, spec.IntroKey);
            intro.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            top.Children.Add(intro);

            var pick = new Button { Height = 36, Padding = new Thickness(14, 0, 14, 0), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            pick.SetResourceReference(ContentProperty, "Str_Import_Choose");
            pick.Click += (_, _) => ChooseFile();
            top.Children.Add(pick);

            _fileText.Margin = new Thickness(0, 8, 0, 0);
            _fileText.FontSize = 12;
            _fileText.TextTrimming = TextTrimming.CharacterEllipsis;
            _fileText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            top.Children.Add(_fileText);
            Grid.SetRow(top, 0);
            root.Children.Add(top);

            // ---- middle: the mapping (scrolls)
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 14, 0, 0) };
            var middle = new StackPanel();
            var mapTitle = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6), Visibility = Visibility.Collapsed };
            mapTitle.SetResourceReference(TextBlock.TextProperty, "Str_Import_Match");
            mapTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            middle.Children.Add(mapTitle);
            middle.Children.Add(_mapPanel);

            _info.Margin = new Thickness(0, 10, 0, 0);
            _info.FontSize = 12;
            _info.TextWrapping = TextWrapping.Wrap;
            _info.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            middle.Children.Add(_info);

            _result.IsReadOnly = true;
            _result.TextWrapping = TextWrapping.Wrap;
            _result.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _result.MaxHeight = 150;
            _result.Margin = new Thickness(0, 10, 0, 0);
            _result.Visibility = Visibility.Collapsed;
            middle.Children.Add(_result);
            scroll.Content = middle;
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);
            _mapTitle = mapTitle;

            // ---- bottom: buttons
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var close = new Button { Width = 90, Margin = new Thickness(0, 0, 8, 0) };
            close.SetResourceReference(ContentProperty, "Str_Common_Close");
            close.Click += (_, _) => _close();
            _import.Padding = new Thickness(16, 0, 16, 0);
            _import.IsEnabled = false;
            _import.SetResourceReference(ContentProperty, "Str_Import_Run");
            _import.SetResourceReference(StyleProperty, "PrimaryButtonStyle");
            _import.Click += (_, _) => RunImport();
            buttons.Children.Add(close);
            buttons.Children.Add(_import);
            Grid.SetRow(buttons, 2);
            root.Children.Add(buttons);

            // title above the three steps
            var shell = new DockPanel();
            var title = new TextBlock { FontSize = 19, FontWeight = FontWeights.SemiBold };
            title.SetResourceReference(TextBlock.TextProperty, spec.TitleKey);
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            DockPanel.SetDock(title, Dock.Top);
            shell.Children.Add(title);
            shell.Children.Add(root);
            Content = shell;
        }

        private TextBlock _mapTitle;

        private void ChooseFile()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = Loc.Get("Str_Import_FileFilter") + "|*.csv;*.txt|*.*|*.*",
                Title = Loc.Get("Str_Import_Choose")
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            try
            {
                _table = CsvTable.ReadFile(dialog.FileName);
            }
            catch (Exception ex)
            {
                _table = null;
                _fileText.Text = Loc.Format("Str_Import_ReadFailed", ex.Message);
                return;
            }

            _fileText.Text = Path.GetFileName(dialog.FileName);
            _result.Visibility = Visibility.Collapsed;
            BuildMapping();
        }

        private void BuildMapping()
        {
            _mapPanel.Children.Clear();
            _maps.Clear();

            if (_table == null || _table.Headers.Count == 0 || _table.Rows.Count == 0)
            {
                _mapTitle.Visibility = Visibility.Collapsed;
                _info.Text = Loc.Get("Str_Import_Empty");
                _import.IsEnabled = false;
                return;
            }

            _mapTitle.Visibility = Visibility.Visible;
            var columns = new List<string> { Loc.Get("Str_Import_NoColumn") };
            columns.AddRange(_table.Headers.Select((h, i) => string.IsNullOrWhiteSpace(h) ? Loc.Format("Str_Import_ColumnN", i + 1) : h));

            foreach (var field in _spec.Fields)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
                label.SetResourceReference(TextBlock.TextProperty, field.LabelKey);
                label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
                if (field.Required) label.Text += " *";
                label.Loaded += (_, _) => { if (field.Required && !label.Text.EndsWith(" *")) label.Text += " *"; };

                var combo = new ComboBox { ItemsSource = columns, SelectedIndex = GuessColumn(field) + 1 };
                combo.SelectionChanged += (_, _) => UpdateState();
                Grid.SetColumn(combo, 1);

                row.Children.Add(label);
                row.Children.Add(combo);
                _mapPanel.Children.Add(row);
                _maps[field.Key] = combo;
            }
            UpdateState();
        }

        /// <summary>The column whose header matches the field's label or one of its aliases, or -1.</summary>
        private int GuessColumn(CsvField field)
        {
            var wanted = field.Aliases.Append(Loc.Get(field.LabelKey)).Append(field.Key).Select(CsvTable.Normalize).ToHashSet();
            for (int i = 0; i < _table.Headers.Count; i++)
                if (wanted.Contains(CsvTable.Normalize(_table.Headers[i]))) return i;
            return -1;
        }

        private void UpdateState()
        {
            bool ready = _spec.Fields.Where(f => f.Required).All(f => _maps.TryGetValue(f.Key, out var c) && c.SelectedIndex > 0);
            _import.IsEnabled = ready;
            _info.Text = ready
                ? Loc.Format("Str_Import_Ready", _table.Rows.Count)
                : Loc.Get("Str_Import_NeedRequired");
        }

        private void RunImport()
        {
            int added = 0, skipped = 0;
            var problems = new List<string>();

            for (int r = 0; r < _table.Rows.Count; r++)
            {
                var cells = _table.Rows[r];
                var values = new Dictionary<string, string>();
                foreach (var field in _spec.Fields)
                {
                    int column = _maps[field.Key].SelectedIndex - 1;
                    values[field.Key] = column >= 0 && column < cells.Length ? cells[column].Trim() : string.Empty;
                }

                string error;
                try { error = _spec.ImportRow(values); }
                catch (Exception ex) { error = ex.Message; }

                if (error == null) added++;
                else
                {
                    skipped++;
                    if (problems.Count < 12) problems.Add(Loc.Format("Str_Import_RowProblem", r + 2, error));   // +2: header line, 1-based
                }
            }

            _spec.Done?.Invoke();

            string text = Loc.Format("Str_Import_Result", added, skipped);
            if (problems.Count > 0) text += Environment.NewLine + string.Join(Environment.NewLine, problems);
            _result.Text = text;
            _result.Visibility = Visibility.Visible;
            _import.IsEnabled = false;   // a second press would add everything again
            _info.Text = string.Empty;
        }
    }

    /// <summary>The imports the pages offer.</summary>
    public static class CsvImports
    {
        public static void Borrowers(Window owner, Action done)
        {
            var manager = BorrowerManager.Instance;
            CsvImportDialog.Show(owner, new CsvImportSpec
            {
                TitleKey = "Str_Import_BorrowersTitle",
                IntroKey = "Str_Import_BorrowersIntro",
                Fields = new[]
                {
                    new CsvField("Name", "Str_Import_FName", true, "name", "fullname", "borrower", "nombre"),
                    new CsvField("Contact", "Str_Import_FContact", false, "contact", "phone", "email", "mobile", "telefono", "contacto"),
                    new CsvField("Address", "Str_Import_FAddress", false, "address", "direccion"),
                    new CsvField("Notes", "Str_Import_FNotes", false, "notes", "note", "notas"),
                },
                ImportRow = v =>
                {
                    if (v["Name"].Length == 0) return Loc.Get("Str_Import_NameEmpty");
                    if (manager.Borrowers.Any(b => string.Equals(b.Name?.Trim(), v["Name"], StringComparison.CurrentCultureIgnoreCase)))
                        return Loc.Get("Str_Import_AlreadyThere");
                    manager.Add(new Borrower { Name = v["Name"], Contact = v["Contact"], Address = v["Address"], Notes = v["Notes"] });
                    return null;
                },
                Done = done
            });
        }

        public static void Expenses(Window owner, Action done)
        {
            var manager = ExpenseManager.Instance;
            CsvImportDialog.Show(owner, new CsvImportSpec
            {
                TitleKey = "Str_Import_ExpensesTitle",
                IntroKey = "Str_Import_ExpensesIntro",
                Fields = new[]
                {
                    new CsvField("Name", "Str_Import_FName", true, "name", "bill", "description", "payee", "nombre"),
                    new CsvField("Amount", "Str_Import_FAmount", true, "amount", "value", "cost", "total", "monto"),
                    new CsvField("Due", "Str_Import_FDue", false, "due", "duedate", "date", "fecha", "vence"),
                    new CsvField("Category", "Str_Import_FCategory", false, "category", "type", "categoria"),
                    new CsvField("Paid", "Str_Import_FPaid", false, "paid", "paiddate", "datepaid", "pagado"),
                    new CsvField("Tags", "Str_Import_FTags", false, "tags", "tag", "etiquetas"),
                    new CsvField("Notes", "Str_Import_FNotes", false, "notes", "note", "notas"),
                },
                ImportRow = v =>
                {
                    if (v["Name"].Length == 0) return Loc.Get("Str_Import_NameEmpty");
                    if (!CsvParse.TryAmount(v["Amount"], out var amount) || amount <= 0m) return Loc.Format("Str_Import_BadAmount", v["Amount"]);

                    DateTime due = DateTime.Today;
                    if (v["Due"].Length > 0 && !CsvParse.TryDate(v["Due"], out due)) return Loc.Format("Str_Import_BadDate", v["Due"]);

                    // Category: by name (any language) or enum name; anything else becomes your own "Other" category.
                    var category = ExpenseCategory.Other;
                    string custom = string.Empty;
                    if (v["Category"].Length > 0)
                    {
                        var match = ExpenseCategories.All.FirstOrDefault(c =>
                            string.Equals(c.Label, v["Category"], StringComparison.CurrentCultureIgnoreCase)
                            || string.Equals(c.Category.ToString(), v["Category"].Replace(" ", string.Empty), StringComparison.OrdinalIgnoreCase));
                        if (match != null) category = match.Category;
                        else custom = v["Category"];
                    }

                    DateTime? paid = null;
                    if (v["Paid"].Length > 0)
                    {
                        if (CsvParse.TryDate(v["Paid"], out var paidDate)) paid = paidDate.Date <= DateTime.Today ? paidDate.Date : DateTime.Today;
                        else if (new[] { "yes", "y", "true", "1", "paid", "si", "pagado" }.Contains(v["Paid"].ToLowerInvariant())) paid = DateTime.Today;
                    }

                    if (manager.Expenses.Any(x => x.Amount == amount && x.DueDate.Date == due.Date
                        && string.Equals(x.Name, v["Name"], StringComparison.CurrentCultureIgnoreCase)))
                        return Loc.Get("Str_Import_AlreadyThere");

                    manager.Add(new Expense
                    {
                        Name = v["Name"], Amount = amount, DueDate = due.Date, Category = category, CustomCategory = custom,
                        PaidDate = paid, Tags = v["Tags"], Notes = v["Notes"]
                    });
                    return null;
                },
                Done = done
            });
        }
    }
}