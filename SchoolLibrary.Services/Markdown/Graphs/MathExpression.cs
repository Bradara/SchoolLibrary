using System.Globalization;
using System.Text;

namespace SchoolLibrary.Services.Markdown.Graphs;

/// <summary>
/// A formula in x, written the way it is written in school: "2x^2 - 3x + 1", "sin(x)", "|x - 2|",
/// "√(x)", "x²", "2,5x". The text is parsed into a tree of small functions that only compute; nothing is
/// compiled or executed. Supported: + − * / ^ (power is right-associative, −x^2 = −(x^2)), implicit
/// multiplication ("2x", "3(x+1)", "(x+1)(x−1)"), parentheses, |…| for the absolute value, the constants
/// pi (π) and e, and the functions listed in <see cref="Functions"/>. Angles are in radians.
/// </summary>
public sealed class MathExpression
{
    public const int MaxLength = 200;
    private const int MaxDepth = 40;

    private static readonly Dictionary<string, Func<double, double>> Functions = new(StringComparer.Ordinal)
    {
        ["sin"] = Math.Sin,
        ["cos"] = Math.Cos,
        ["tan"] = Math.Tan,
        ["tg"] = Math.Tan,
        ["cot"] = v => 1 / Math.Tan(v),
        ["cotg"] = v => 1 / Math.Tan(v),
        ["ctg"] = v => 1 / Math.Tan(v),
        ["asin"] = Math.Asin,
        ["arcsin"] = Math.Asin,
        ["acos"] = Math.Acos,
        ["arccos"] = Math.Acos,
        ["atan"] = Math.Atan,
        ["arctg"] = Math.Atan,
        ["arctan"] = Math.Atan,
        ["sqrt"] = Math.Sqrt,
        ["√"] = Math.Sqrt,
        ["abs"] = Math.Abs,
        ["ln"] = Math.Log,
        ["log"] = Math.Log10,
        ["lg"] = Math.Log10,
        ["log2"] = Math.Log2,
        ["exp"] = Math.Exp,
        ["floor"] = Math.Floor,
        ["ceil"] = Math.Ceiling,
        ["round"] = v => Math.Round(v, MidpointRounding.AwayFromZero),
        ["sign"] = v => double.IsNaN(v) ? double.NaN : Math.Sign(v),
    };

    private static readonly Dictionary<string, double> Constants = new(StringComparer.Ordinal)
    {
        ["pi"] = Math.PI,
        ["π"] = Math.PI,
        ["e"] = Math.E,
    };

    // Names tried longest first, so "asin" is not read as "a"… and "exp" not as "e·x·p"
    private static readonly string[] Names = Functions.Keys.Concat(Constants.Keys).Append("x")
        .OrderByDescending(n => n.Length).ToArray();

    private readonly Func<double, double> _evaluate;

    private MathExpression(string text, Func<double, double> evaluate)
    {
        Text = text;
        _evaluate = evaluate;
    }

    /// <summary>The formula as written.</summary>
    public string Text { get; }

    /// <summary>The value at x; NaN where the formula has no value (√ of a negative, 1/0 gives ±∞).</summary>
    public double Evaluate(double x) => _evaluate(x);

    /// <summary>Parses a formula; throws <see cref="GraphException"/> with a reason in Bulgarian.</summary>
    public static MathExpression Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new GraphException("липсва формула.");
        }

        if (text.Length > MaxLength)
        {
            throw new GraphException($"формулата е по-дълга от {MaxLength} знака.");
        }

        var parser = new Parser(Tokenize(text));
        return new MathExpression(text.Trim(), parser.ParseAll());
    }

    private enum Kind { Number, X, Constant, Function, Plus, Minus, Times, Divide, Power, Open, Close, Bar, Square, Cube }

    private readonly record struct Token(Kind Kind, double Value = 0, string Name = "");

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        var i = 0;

        while (i < text.Length)
        {
            var c = text[i];

            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            if (char.IsAsciiDigit(c) || ((c == '.' || c == ',') && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
            {
                tokens.Add(new Token(Kind.Number, ReadNumber(text, ref i)));
                continue;
            }

            var simple = c switch
            {
                '+' => Kind.Plus,
                '-' or '−' or '–' => Kind.Minus,
                '*' or '·' or '×' or '⋅' => Kind.Times,
                '/' or '÷' or ':' => Kind.Divide,
                '^' => Kind.Power,
                '(' or '[' => Kind.Open,
                ')' or ']' => Kind.Close,
                '|' => Kind.Bar,
                '²' => Kind.Square,
                '³' => Kind.Cube,
                _ => (Kind?)null,
            };

            if (simple != null)
            {
                tokens.Add(new Token(simple.Value));
                i++;
                continue;
            }

            if (c == '√')
            {
                tokens.Add(new Token(Kind.Function, Name: "√"));
                i++;
                continue;
            }

            if (char.IsLetter(c))
            {
                tokens.AddRange(ReadWord(text, ref i));
                continue;
            }

            throw new GraphException($"непознат знак „{c}“.");
        }

        return tokens;
    }

    private static double ReadNumber(string text, ref int i)
    {
        var digits = new StringBuilder();
        var hasPoint = false;

        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsAsciiDigit(c))
            {
                digits.Append(c);
            }
            else if ((c == '.' || c == ',') && !hasPoint && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]))
            {
                digits.Append('.');
                hasPoint = true;
            }
            else
            {
                break;
            }

            i++;
        }

        return double.Parse(digits.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Reads a word and splits it into known names, so "xsin", "pix" and "2xx" work; a word that cannot
    /// be split ("sinn", "y") is reported whole.
    /// </summary>
    private static IEnumerable<Token> ReadWord(string text, ref int i)
    {
        var end = i;
        while (end < text.Length && char.IsLetter(text[end]))
        {
            end++;
        }

        // log2 is the one name with a digit
        if (end < text.Length && text[end] == '2' && text[i..end].EndsWith("log", StringComparison.Ordinal))
        {
            end++;
        }

        var word = text[i..end];
        i = end;

        var tokens = new List<Token>();
        var position = 0;
        while (position < word.Length)
        {
            var name = Names.FirstOrDefault(n =>
                string.CompareOrdinal(word, position, n, 0, n.Length) == 0 || (n == "x" && word[position] == 'X'))
                ?? throw new GraphException($"непознато име „{word}“ (променливата е x).");

            position += name.Length;
            tokens.Add(name == "x"
                ? new Token(Kind.X)
                : Constants.TryGetValue(name, out var value)
                    ? new Token(Kind.Constant, value)
                    : new Token(Kind.Function, Name: name));
        }

        return tokens;
    }

    private sealed class Parser
    {
        private readonly List<Token> _tokens;
        private int _position;
        private int _depth;
        private int _openBars;

        public Parser(List<Token> tokens) => _tokens = tokens;

        private Token? Current => _position < _tokens.Count ? _tokens[_position] : null;

        public Func<double, double> ParseAll()
        {
            var result = ParseSum();

            if (Current is { } extra)
            {
                throw new GraphException(extra.Kind == Kind.Close
                    ? "има затваряща скоба без отваряща."
                    : "формулата не е довършена правилно.");
            }

            return result;
        }

        private bool Accept(Kind kind)
        {
            if (Current?.Kind == kind)
            {
                _position++;
                return true;
            }

            return false;
        }

        private Func<double, double> ParseSum()
        {
            var left = ParseProduct();

            while (true)
            {
                if (Accept(Kind.Plus))
                {
                    var (a, b) = (left, ParseProduct());
                    left = x => a(x) + b(x);
                }
                else if (Accept(Kind.Minus))
                {
                    var (a, b) = (left, ParseProduct());
                    left = x => a(x) - b(x);
                }
                else
                {
                    return left;
                }
            }
        }

        private Func<double, double> ParseProduct()
        {
            var left = ParseUnary();

            while (true)
            {
                if (Accept(Kind.Times))
                {
                    var (a, b) = (left, ParseUnary());
                    left = x => a(x) * b(x);
                }
                else if (Accept(Kind.Divide))
                {
                    var (a, b) = (left, ParseUnary());
                    left = x => a(x) / b(x);
                }
                else if (StartsImplicitFactor())
                {
                    // "2x", "3(x+1)", "x sin(x)": a factor right after another one multiplies
                    var (a, b) = (left, ParsePower());
                    left = x => a(x) * b(x);
                }
                else
                {
                    return left;
                }
            }
        }

        // Inside |…| a bar closes the absolute value, so it cannot start a new factor there
        private bool StartsImplicitFactor() => Current?.Kind switch
        {
            Kind.Number or Kind.X or Kind.Constant or Kind.Function or Kind.Open => true,
            Kind.Bar => _openBars == 0,
            _ => false,
        };

        private Func<double, double> ParseUnary()
        {
            if (Accept(Kind.Minus))
            {
                var operand = Nested(ParseUnary);
                return x => -operand(x);
            }

            if (Accept(Kind.Plus))
            {
                return Nested(ParseUnary);
            }

            return ParsePower();
        }

        private Func<double, double> ParsePower()
        {
            var baseValue = ParsePostfix();

            if (Accept(Kind.Power))
            {
                var exponent = Nested(ParseUnary);
                return x => Math.Pow(baseValue(x), exponent(x));
            }

            return baseValue;
        }

        private Func<double, double> ParsePostfix()
        {
            var value = ParsePrimary();

            while (true)
            {
                if (Accept(Kind.Square))
                {
                    var a = value;
                    value = x => { var v = a(x); return v * v; };
                }
                else if (Accept(Kind.Cube))
                {
                    var a = value;
                    value = x => { var v = a(x); return v * v * v; };
                }
                else
                {
                    return value;
                }
            }
        }

        private Func<double, double> ParsePrimary()
        {
            var token = Current ?? throw new GraphException("формулата свършва неочаквано.");
            _position++;

            switch (token.Kind)
            {
                case Kind.Number:
                case Kind.Constant:
                    var value = token.Value;
                    return _ => value;

                case Kind.X:
                    return x => x;

                case Kind.Open:
                    var inner = Nested(ParseSum);
                    if (!Accept(Kind.Close))
                    {
                        throw new GraphException("липсва затваряща скоба.");
                    }

                    return inner;

                case Kind.Bar:
                    _openBars++;
                    var absolute = Nested(ParseSum);
                    _openBars--;
                    if (!Accept(Kind.Bar))
                    {
                        throw new GraphException("липсва затварящата черта на модула |…|.");
                    }

                    return x => Math.Abs(absolute(x));

                case Kind.Function:
                    var function = Functions[token.Name];
                    if (token.Name == "√")
                    {
                        // "√x", "√2", "√(x+1)"; √x² is √(x²)
                        var radicand = Nested(ParsePostfix);
                        return x => function(radicand(x));
                    }

                    if (Current?.Kind is not (Kind.Open or Kind.Bar))
                    {
                        throw new GraphException($"след {token.Name} трябва скоба, например {token.Name}(x).");
                    }

                    // The argument is the bracketed part: sin(x)^2 is (sin x)²
                    var argument = Nested(ParsePrimary);
                    return x => function(argument(x));

                default:
                    throw new GraphException("на това място се очаква число, x или скоба.");
            }
        }

        private Func<double, double> Nested(Func<Func<double, double>> parse)
        {
            if (++_depth > MaxDepth)
            {
                throw new GraphException("формулата е твърде дълбоко вложена.");
            }

            var result = parse();
            _depth--;
            return result;
        }
    }
}
