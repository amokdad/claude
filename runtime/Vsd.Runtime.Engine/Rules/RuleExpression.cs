using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Vsd.Runtime.Engine.Calendar;

namespace Vsd.Runtime.Engine.Rules
{
    /// <summary>
    /// Small expression language used by variables (<c>expression</c>), fees (<c>amountExpression</c>),
    /// <c>op: expr</c> conditions, updateField <c>valueExpression</c> and mapping sources.
    /// Grammar: literals (numbers, 'strings', "strings", true, false, null, ISO durations such as P30D),
    /// paths (form.a.b), operators || &amp;&amp; == != &lt; &lt;= &gt; &gt;= + - * / % ! and unary minus,
    /// parentheses and function calls (see <see cref="CallFunction"/>).
    /// </summary>
    public static class RuleExpression
    {
        public static object Evaluate(string expression, IRuleContext ctx)
        {
            if (string.IsNullOrWhiteSpace(expression)) return null;
            var parser = new Parser(Tokenize(expression), ctx);
            var value = parser.ParseOr();
            if (!parser.AtEnd) throw new FormatException("Unexpected token '" + parser.Current.Text + "' in expression: " + expression);
            return value;
        }

        private enum Kind { Number, String, Ident, Op, LParen, RParen, Comma, End }

        private sealed class Token
        {
            public Kind Kind;
            public string Text;
        }

        private static List<Token> Tokenize(string s)
        {
            var tokens = new List<Token>();
            var i = 0;
            while (i < s.Length)
            {
                var c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (char.IsDigit(c) || (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1])))
                {
                    var start = i;
                    while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                    tokens.Add(new Token { Kind = Kind.Number, Text = s.Substring(start, i - start) });
                    continue;
                }
                if (c == '\'' || c == '"')
                {
                    var sb = new StringBuilder();
                    i++;
                    while (i < s.Length && s[i] != c)
                    {
                        if (s[i] == '\\' && i + 1 < s.Length) i++;
                        sb.Append(s[i++]);
                    }
                    if (i >= s.Length) throw new FormatException("Unterminated string in expression: " + s);
                    i++;
                    tokens.Add(new Token { Kind = Kind.String, Text = sb.ToString() });
                    continue;
                }
                if (char.IsLetter(c) || c == '_' || c == '$')
                {
                    var start = i;
                    while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_' || s[i] == '.' || s[i] == '$')) i++;
                    tokens.Add(new Token { Kind = Kind.Ident, Text = s.Substring(start, i - start) });
                    continue;
                }
                if (c == '(') { tokens.Add(new Token { Kind = Kind.LParen, Text = "(" }); i++; continue; }
                if (c == ')') { tokens.Add(new Token { Kind = Kind.RParen, Text = ")" }); i++; continue; }
                if (c == ',') { tokens.Add(new Token { Kind = Kind.Comma, Text = "," }); i++; continue; }
                var two = i + 1 < s.Length ? s.Substring(i, 2) : null;
                if (two == "&&" || two == "||" || two == "==" || two == "!=" || two == "<=" || two == ">=")
                {
                    tokens.Add(new Token { Kind = Kind.Op, Text = two });
                    i += 2;
                    continue;
                }
                if ("+-*/%<>!".IndexOf(c) >= 0)
                {
                    tokens.Add(new Token { Kind = Kind.Op, Text = c.ToString() });
                    i++;
                    continue;
                }
                throw new FormatException("Unexpected character '" + c + "' in expression: " + s);
            }
            tokens.Add(new Token { Kind = Kind.End, Text = "" });
            return tokens;
        }

        private sealed class Parser
        {
            private readonly List<Token> _t;
            private readonly IRuleContext _ctx;
            private int _p;

            public Parser(List<Token> tokens, IRuleContext ctx) { _t = tokens; _ctx = ctx; }

            public Token Current => _t[_p];
            public bool AtEnd => Current.Kind == Kind.End;

            private bool IsOp(params string[] ops) => Current.Kind == Kind.Op && ops.Contains(Current.Text);

            public object ParseOr()
            {
                var left = ParseAnd();
                while (IsOp("||"))
                {
                    _p++;
                    var right = ParseAnd();
                    left = RuleValues.Truthy(left) || RuleValues.Truthy(right);
                }
                return left;
            }

            private object ParseAnd()
            {
                var left = ParseEquality();
                while (IsOp("&&"))
                {
                    _p++;
                    var right = ParseEquality();
                    left = RuleValues.Truthy(left) && RuleValues.Truthy(right);
                }
                return left;
            }

            private object ParseEquality()
            {
                var left = ParseRelational();
                while (IsOp("==", "!="))
                {
                    var op = Current.Text;
                    _p++;
                    var right = ParseRelational();
                    var eq = RuleValues.AreEqual(left, right);
                    left = op == "==" ? eq : !eq;
                }
                return left;
            }

            private object ParseRelational()
            {
                var left = ParseAdditive();
                while (IsOp("<", "<=", ">", ">="))
                {
                    var op = Current.Text;
                    _p++;
                    var right = ParseAdditive();
                    var cmp = RuleValues.Compare(left, right);
                    if (cmp == null) left = false;
                    else if (op == "<") left = cmp < 0;
                    else if (op == "<=") left = cmp <= 0;
                    else if (op == ">") left = cmp > 0;
                    else left = cmp >= 0;
                }
                return left;
            }

            private object ParseAdditive()
            {
                var left = ParseMultiplicative();
                while (IsOp("+", "-"))
                {
                    var op = Current.Text;
                    _p++;
                    var right = ParseMultiplicative();
                    left = op == "+" ? Add(left, right) : Subtract(left, right);
                }
                return left;
            }

            private object ParseMultiplicative()
            {
                var left = ParseUnary();
                while (IsOp("*", "/", "%"))
                {
                    var op = Current.Text;
                    _p++;
                    var right = ParseUnary();
                    if (!RuleValues.TryNumber(left, out var a) || !RuleValues.TryNumber(right, out var b)) { left = null; continue; }
                    if (op == "*") left = a * b;
                    else if (op == "/") left = b == 0 ? (object)null : a / b;
                    else left = b == 0 ? (object)null : a % b;
                }
                return left;
            }

            private object ParseUnary()
            {
                if (IsOp("!"))
                {
                    _p++;
                    return !RuleValues.Truthy(ParseUnary());
                }
                if (IsOp("-"))
                {
                    _p++;
                    var v = ParseUnary();
                    return RuleValues.TryNumber(v, out var d) ? -d : (object)null;
                }
                return ParsePrimary();
            }

            private object ParsePrimary()
            {
                var tok = Current;
                switch (tok.Kind)
                {
                    case Kind.Number:
                        _p++;
                        return double.Parse(tok.Text, CultureInfo.InvariantCulture);
                    case Kind.String:
                        _p++;
                        return tok.Text;
                    case Kind.LParen:
                        _p++;
                        var inner = ParseOr();
                        Expect(Kind.RParen);
                        return inner;
                    case Kind.Ident:
                        _p++;
                        if (Current.Kind == Kind.LParen)
                        {
                            _p++;
                            var args = new List<object>();
                            if (Current.Kind != Kind.RParen)
                            {
                                args.Add(ParseOr());
                                while (Current.Kind == Kind.Comma) { _p++; args.Add(ParseOr()); }
                            }
                            Expect(Kind.RParen);
                            return CallFunction(tok.Text, args, _ctx);
                        }
                        if (tok.Text == "true") return true;
                        if (tok.Text == "false") return false;
                        if (tok.Text == "null") return null;
                        if (IsoDuration.TryParse(tok.Text, out var duration)) return duration;
                        return _ctx.Resolve(tok.Text);
                    default:
                        throw new FormatException("Unexpected token '" + tok.Text + "'");
                }
            }

            private void Expect(Kind kind)
            {
                if (Current.Kind != kind) throw new FormatException("Expected " + kind + " but found '" + Current.Text + "'");
                _p++;
            }
        }

        private static object Add(object a, object b)
        {
            if (b is IsoDuration db && RuleValues.TryDate(a, out var da)) return db.AddTo(da, 1);
            if (a is IsoDuration dd && RuleValues.TryDate(b, out var dt)) return dd.AddTo(dt, 1);
            if (RuleValues.TryNumber(a, out var x) && RuleValues.TryNumber(b, out var y) && !(a is string && b is string)) return x + y;
            if (a is string || b is string) return (RuleValues.ToText(a) ?? "") + (RuleValues.ToText(b) ?? "");
            return null;
        }

        private static object Subtract(object a, object b)
        {
            if (b is IsoDuration db && RuleValues.TryDate(a, out var da)) return db.AddTo(da, -1);
            if (RuleValues.TryDate(a, out var d1) && RuleValues.TryDate(b, out var d2) && !(RuleValues.TryNumber(a, out _))) return (d1 - d2).TotalDays;
            if (RuleValues.TryNumber(a, out var x) && RuleValues.TryNumber(b, out var y)) return x - y;
            return null;
        }

        /// <summary>
        /// Built-in functions: sum, min, max, count, len, coalesce, now, today, addDays, addMonths, addYears,
        /// round, abs, lower, upper, contains, isEmpty.
        /// </summary>
        public static object CallFunction(string name, List<object> args, IRuleContext ctx)
        {
            object Arg(int i) => i < args.Count ? args[i] : null;
            IEnumerable<double> Numbers() => args.SelectMany(RuleValues.Items).Select(v => RuleValues.TryNumber(v, out var d) ? (double?)d : null).Where(d => d.HasValue).Select(d => d.Value);

            switch (name)
            {
                case "sum": return Numbers().Sum();
                case "min": { var n = Numbers().ToList(); return n.Count == 0 ? (object)null : n.Min(); }
                case "max": { var n = Numbers().ToList(); return n.Count == 0 ? (object)null : n.Max(); }
                case "count": return (double)args.SelectMany(RuleValues.Items).Count(v => v != null);
                case "len": return Arg(0) is string s ? s.Length : (double)RuleValues.Items(Arg(0)).Count(v => v != null);
                case "coalesce": return args.FirstOrDefault(v => !RuleValues.IsEmpty(v));
                case "now": return ctx.NowUtc;
                case "today": return ctx.NowUtc.Date;
                case "addDays": return AddDate(Arg(0), Arg(1), (d, n) => d.AddDays(n));
                case "addMonths": return AddDate(Arg(0), Arg(1), (d, n) => d.AddMonths((int)n));
                case "addYears": return AddDate(Arg(0), Arg(1), (d, n) => d.AddYears((int)n));
                case "round":
                {
                    if (!RuleValues.TryNumber(Arg(0), out var v)) return null;
                    var digits = RuleValues.TryNumber(Arg(1), out var dg) ? (int)dg : 0;
                    return Math.Round(v, digits, MidpointRounding.AwayFromZero);
                }
                case "abs": return RuleValues.TryNumber(Arg(0), out var a) ? Math.Abs(a) : (object)null;
                case "lower": return RuleValues.ToText(Arg(0))?.ToLowerInvariant();
                case "upper": return RuleValues.ToText(Arg(0))?.ToUpperInvariant();
                case "contains": return ConditionEvaluator.ContainsValue(Arg(0), Arg(1));
                case "isEmpty": return RuleValues.IsEmpty(Arg(0));
                default: throw new FormatException("Unknown function '" + name + "'");
            }
        }

        private static object AddDate(object date, object amount, Func<DateTime, double, DateTime> add)
        {
            if (!RuleValues.TryDate(date, out var d) || !RuleValues.TryNumber(amount, out var n)) return null;
            return add(d, n);
        }
    }
}
