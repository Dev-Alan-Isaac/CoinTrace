using System.Globalization;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// Evaluates what the calculator page shows. The input is the list of keys pressed (digits one by one, functions as "sin(", a finished result as one number),
/// so "esin(" can never be read wrong. Numbers always use "." (invariant culture).
/// </summary>
public static class CalcEngine
{
    public static readonly string[] FunctionKeys = ["sin(", "cos(", "tan(", "ln(", "log(", "√("];

    /// <summary>The value of the keys; open brackets are closed for you. Throws FormatException (not a valid expression) or ArithmeticException (no real result).</summary>
    public static double Evaluate(IReadOnlyList<string> keys, bool degrees)
    {
        var tokens = Lex(keys);
        int open = tokens.Count(t => t.Kind is Kind.Open or Kind.Func) - tokens.Count(t => t.Kind == Kind.Close);
        for (int i = 0; i < open; i++) tokens.Add(new Token(Kind.Close, ")", 0));

        var parser = new Parser(tokens, degrees);
        double value = parser.ParseAll();
        if (!double.IsFinite(value)) throw new ArithmeticException();
        return Clean(value);
    }

    /// <summary>12 significant digits, and the tiny noise of floating point (sin 180° = 1.2e-16) shown as 0.</summary>
    public static double Clean(double value)
    {
        value = double.Parse(value.ToString("G12", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return Math.Abs(value) < 1e-12 ? 0 : value;
    }

    public static string Format(double value) => Clean(value).ToString("G12", CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- lexer

    private enum Kind { Num, Add, Sub, Mul, Div, Pow, Open, Close, Fact, Pct, Const, Func }

    private readonly record struct Token(Kind Kind, string Text, double Value);

    private static List<Token> Lex(IReadOnlyList<string> keys)
    {
        var list = new List<Token>();
        string number = "";
        void FlushNumber()
        {
            if (number.Length == 0) return;
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) throw new FormatException();
            list.Add(new Token(Kind.Num, number, v));
            number = "";
        }

        foreach (string key in keys)
        {
            if (key.Length == 1 && (char.IsDigit(key[0]) || key[0] == '.')) { number += key; continue; }
            FlushNumber();
            // a finished result is one key such as "12.5", "-3" or "1E+15"
            if (key.Length > 1 && double.TryParse(key, NumberStyles.Float, CultureInfo.InvariantCulture, out double literal))
            {
                list.Add(new Token(Kind.Num, key, literal));
                continue;
            }
            list.Add(key switch
            {
                "+" => new Token(Kind.Add, key, 0),
                "−" or "-" => new Token(Kind.Sub, key, 0),
                "×" or "*" => new Token(Kind.Mul, key, 0),
                "÷" or "/" => new Token(Kind.Div, key, 0),
                "^" => new Token(Kind.Pow, key, 0),
                "(" => new Token(Kind.Open, key, 0),
                ")" => new Token(Kind.Close, key, 0),
                "!" => new Token(Kind.Fact, key, 0),
                "%" => new Token(Kind.Pct, key, 0),
                "π" => new Token(Kind.Const, key, Math.PI),
                "e" => new Token(Kind.Const, key, Math.E),
                _ when FunctionKeys.Contains(key) => new Token(Kind.Func, key, 0),
                _ => throw new FormatException(),
            });
        }
        FlushNumber();
        return list;
    }

    // ---------------------------------------------------------------- parser (+ - then × ÷ and "2π", then unary minus, then ^, then ! and %)

    private sealed class Parser(List<Token> tokens, bool degrees)
    {
        private int _pos;

        private Token? Peek => _pos < tokens.Count ? tokens[_pos] : null;

        public double ParseAll()
        {
            if (tokens.Count == 0) throw new FormatException();
            double v = Expr();
            if (_pos != tokens.Count) throw new FormatException();
            return v;
        }

        private double Expr()
        {
            double left = Term();
            while (Peek is { Kind: Kind.Add or Kind.Sub } t)
            {
                _pos++;
                double right = Term();
                left = t.Kind == Kind.Add ? left + right : left - right;
            }
            return left;
        }

        private double Term()
        {
            double left = Unary();
            while (true)
            {
                if (Peek is { Kind: Kind.Mul or Kind.Div } t)
                {
                    _pos++;
                    double right = Unary();
                    if (t.Kind == Kind.Div && right == 0) throw new ArithmeticException();
                    left = t.Kind == Kind.Mul ? left * right : left / right;
                }
                else if (Peek is { Kind: Kind.Num or Kind.Const or Kind.Func or Kind.Open })
                {
                    left *= Unary();   // "2π", "3(4+1)"
                }
                else return left;
            }
        }

        private double Unary()
        {
            if (Peek is { Kind: Kind.Sub }) { _pos++; return -Unary(); }
            if (Peek is { Kind: Kind.Add }) { _pos++; return Unary(); }
            return Power();
        }

        private double Power()
        {
            double b = Postfix();
            if (Peek is { Kind: Kind.Pow })
            {
                _pos++;
                return Math.Pow(b, Unary());   // right to left: 2^3^2 = 2^9
            }
            return b;
        }

        private double Postfix()
        {
            double v = Primary();
            while (Peek is { Kind: Kind.Fact or Kind.Pct } t)
            {
                _pos++;
                v = t.Kind == Kind.Pct ? v / 100 : Factorial(v);
            }
            return v;
        }

        private double Primary()
        {
            if (Peek is not { } t) throw new FormatException();
            _pos++;
            switch (t.Kind)
            {
                case Kind.Num:
                case Kind.Const:
                    return t.Value;
                case Kind.Open:
                    return Closed(Expr());
                case Kind.Func:
                    return Apply(t.Text, Closed(Expr()));
                default:
                    throw new FormatException();
            }
        }

        private double Closed(double value)
        {
            if (Peek is not { Kind: Kind.Close }) throw new FormatException();
            _pos++;
            return value;
        }

        private double Apply(string function, double x)
        {
            double angle = degrees ? x * Math.PI / 180 : x;
            return function switch
            {
                "sin(" => Math.Sin(angle),
                "cos(" => Math.Cos(angle),
                "tan(" => Math.Tan(angle),
                "ln(" => x > 0 ? Math.Log(x) : throw new ArithmeticException(),
                "log(" => x > 0 ? Math.Log10(x) : throw new ArithmeticException(),
                "√(" => x >= 0 ? Math.Sqrt(x) : throw new ArithmeticException(),
                _ => throw new FormatException(),
            };
        }

        private static double Factorial(double x)
        {
            if (x < 0 || x > 170 || x != Math.Floor(x)) throw new ArithmeticException();
            double r = 1;
            for (int i = 2; i <= (int)x; i++) r *= i;
            return r;
        }
    }
}
