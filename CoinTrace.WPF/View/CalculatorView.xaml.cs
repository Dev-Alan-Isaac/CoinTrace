using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>Basic calculator; the Scientific switch adds the functions on the same page. The maths is in <see cref="CalcEngine"/>.</summary>
public partial class CalculatorView : UserControl
{
    private readonly List<string> _keys = [];   // what was pressed, one entry per key
    private bool _justEvaluated;                // after "=" the shown number is the answer: a digit starts over, an operator continues with it
    private bool _degrees = true;
    private Button? _degreesKey;

    public CalculatorView()
    {
        InitializeComponent();
        BuildKeys();
        ShowHistory();
        Loaded += (_, _) => Focus();
        ThemeManager.LanguageChanged += OnLanguageChanged;
        Unloaded += (_, _) => ThemeManager.LanguageChanged -= OnLanguageChanged;
        Refresh();
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => Refresh();

    // =================================================================
    //  Keys
    // =================================================================

    private void BuildKeys()
    {
        // basic keypad: 4 columns
        string[,] basic =
        {
            { "C", "⌫", "%", "÷" },
            { "7", "8", "9", "×" },
            { "4", "5", "6", "−" },
            { "1", "2", "3", "+" },
            { "±", "0", ".", "=" },
        };
        foreach (string label in basic)
            BasicKeys.Children.Add(MakeKey(label, label is "÷" or "×" or "−" or "+" ? "op" : label == "=" ? "eq" : label is "C" or "⌫" or "%" or "±" ? "fn" : "num"));

        // scientific keys: 3 columns
        string[] sci =
        [
            "Deg", "π", "e",
            "sin", "cos", "tan",
            "ln", "log", "√",
            "x²", "xʸ", "n!",
            "(", ")", "1/x",
        ];
        foreach (string label in sci)
        {
            var key = MakeKey(label, "fn");
            if (label == "Deg") _degreesKey = key;
            SciKeys.Children.Add(key);
        }
    }

    private Button MakeKey(string label, string kind)
    {
        var key = new Button { Content = label, Tag = kind, Style = (Style)FindResource("CalcKeyStyle") };
        key.Click += (_, _) => Press(label);
        return key;
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (SciKeys == null) return;   // fires while the page is being built
        bool scientific = BtnScientific.IsChecked == true;
        SciKeys.Visibility = scientific ? Visibility.Visible : Visibility.Collapsed;
        SciColumn.Width = scientific ? new GridLength(3, GridUnitType.Star) : new GridLength(0);
        Focus();
    }

    // =================================================================
    //  Pressing
    // =================================================================

    private static bool IsOperator(string k) => k is "+" or "−" or "×" or "÷" or "^";

    private static bool IsNumberKey(string k) => k.Length == 1 && (char.IsDigit(k[0]) || k[0] == '.');

    private void Press(string label)
    {
        switch (label)
        {
            case "C":
                _keys.Clear();
                _justEvaluated = false;
                break;
            case "⌫":
                if (_justEvaluated) _keys.Clear();
                else if (_keys.Count > 0) _keys.RemoveAt(_keys.Count - 1);
                _justEvaluated = false;
                break;
            case "=":
                Equals();
                return;
            case "Deg":
                _degrees = !_degrees;
                break;
            case "±":
                Negate();
                break;
            case "x²": Postfix("^", "2"); break;
            case "xʸ": Operator("^"); break;
            case "n!": Postfix("!"); break;
            case "%": Postfix("%"); break;
            case "1/x": Postfix("^", "(", "−", "1", ")"); break;
            case "÷" or "×" or "−" or "+": Operator(label); break;
            case "sin" or "cos" or "tan" or "ln" or "log" or "√": Start(label + "("); break;
            case "π" or "e" or "(": Start(label); break;
            case ")": if (!_justEvaluated) _keys.Add(")"); break;
            case ".": Dot(); break;
            default:
                if (IsNumberKey(label)) Start(label);
                break;
        }
        Refresh();
    }

    /// <summary>A key that begins something new (digit, constant, function, bracket): after "=" it replaces the answer.</summary>
    private void Start(string key)
    {
        if (_justEvaluated) { _keys.Clear(); _justEvaluated = false; }
        _keys.Add(key);
    }

    private void Dot()
    {
        if (_justEvaluated) { _keys.Clear(); _justEvaluated = false; }
        for (int i = _keys.Count - 1; i >= 0 && IsNumberKey(_keys[i]); i--)
            if (_keys[i] == ".") return;   // this number has its dot already
        _keys.Add(".");
    }

    private void Operator(string op)
    {
        _justEvaluated = false;
        if (_keys.Count == 0)
        {
            if (op == "−") _keys.Add(op);   // a number can start with a minus
            return;
        }
        if (IsOperator(_keys[^1]))
        {
            if (_keys.Count == 1) { if (op != "−") _keys[0] = op; return; }
            _keys[^1] = op;   // a new operator replaces the one just typed
            return;
        }
        if (_keys[^1] == "(" && op != "−") return;
        _keys.Add(op);
    }

    private void Postfix(params string[] keys)
    {
        _justEvaluated = false;
        if (_keys.Count == 0 || IsOperator(_keys[^1]) || _keys[^1] == "(") return;
        _keys.AddRange(keys);
    }

    private void Negate()
    {
        _justEvaluated = false;
        if (_keys.Count == 0) return;
        if (_keys is ["−", "(", .., ")"] && Balanced(_keys.Skip(2).Take(_keys.Count - 3)))
        {
            _keys.RemoveAt(_keys.Count - 1);
            _keys.RemoveRange(0, 2);
            return;
        }
        _keys.InsertRange(0, ["−", "("]);
        _keys.Add(")");
    }

    private static bool Balanced(IEnumerable<string> keys)
    {
        int depth = 0;
        foreach (string k in keys)
        {
            if (k == "(" || CalcEngine.FunctionKeys.Contains(k)) depth++;
            else if (k == ")" && --depth < 0) return false;
        }
        return depth == 0;
    }

    private void Equals()
    {
        if (_keys.Count == 0) return;
        string typed = string.Concat(_keys);
        try
        {
            string answer = CalcEngine.Format(CalcEngine.Evaluate(_keys, _degrees));
            TxtPreview.Text = typed + " =";
            _keys.Clear();
            _keys.Add(answer);
            _justEvaluated = true;
            TxtMain.Text = answer.Replace('-', '−');
            CalcHistory.Instance.Add(typed, answer);
            ShowHistory();
        }
        catch (Exception ex) when (ex is FormatException or ArithmeticException)
        {
            TxtPreview.Text = typed;
            TxtMain.Text = Loc.T("Str_Calc_Error");
            _keys.Clear();
            _justEvaluated = false;
        }
    }

    // =================================================================
    //  History
    // =================================================================

    private void ShowHistory()
    {
        HistoryRows.Children.Clear();
        foreach (var entry in CalcHistory.Instance.All)
        {
            var typed = new TextBlock { Text = entry.Expression + " =", FontSize = 13, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right };
            typed.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            var answer = new TextBlock { Text = entry.Answer.Replace('-', '−'), FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right };
            answer.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            var text = new StackPanel();
            text.Children.Add(typed);
            text.Children.Add(answer);
            var row = new Button { Content = text, Style = (Style)FindResource("HistoryRowStyle") };
            row.Click += (_, _) => Recall(entry);
            HistoryRows.Children.Add(row);
        }
        bool any = HistoryRows.Children.Count > 0;
        TxtNoHistory.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        BtnClearHistory.IsEnabled = any;
    }

    /// <summary>Puts an earlier answer back on the display, to carry on from it.</summary>
    private void Recall(CalcEntry entry)
    {
        _keys.Clear();
        _keys.Add(entry.Answer);
        _justEvaluated = true;
        TxtPreview.Text = entry.Expression + " =";
        TxtMain.Text = entry.Answer.Replace('-', '−');
        Focus();
    }

    private void BtnClearHistory_Click(object sender, RoutedEventArgs e)
    {
        CalcHistory.Instance.Clear();
        ShowHistory();
        Focus();
    }

    /// <summary>Shows what was typed, and (small, above) the answer so far when it already makes sense.</summary>
    private void Refresh()
    {
        if (_degreesKey != null) _degreesKey.Content = _degrees ? "Deg" : "Rad";
        if (_justEvaluated) return;

        TxtMain.Text = _keys.Count == 0 ? "0" : string.Concat(_keys);
        string preview = "";
        if (_keys.Count > 1)
        {
            try { preview = "= " + CalcEngine.Format(CalcEngine.Evaluate(_keys, _degrees)).Replace('-', '−'); }
            catch (Exception ex) when (ex is FormatException or ArithmeticException) { }
        }
        TxtPreview.Text = preview;
    }

    // =================================================================
    //  Keyboard
    // =================================================================

    private void UserControl_MouseDown(object sender, MouseButtonEventArgs e) => Focus();

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter: Press("="); e.Handled = true; break;
            case Key.Back: Press("⌫"); e.Handled = true; break;
            case Key.Escape or Key.Delete: Press("C"); e.Handled = true; break;
        }
    }

    private void UserControl_TextInput(object sender, TextCompositionEventArgs e)
    {
        foreach (char c in e.Text)
        {
            string? key = c switch
            {
                >= '0' and <= '9' => c.ToString(),
                '.' or ',' => ".",
                '+' => "+",
                '-' => "−",
                '*' or 'x' => "×",
                '/' => "÷",
                '^' => "^",
                '(' => "(",
                ')' => ")",
                '%' => "%",
                '!' => "n!",
                '=' => "=",
                _ => null,
            };
            if (key != null)
            {
                Press(key == "^" ? "xʸ" : key);
                e.Handled = true;
            }
        }
    }
}
