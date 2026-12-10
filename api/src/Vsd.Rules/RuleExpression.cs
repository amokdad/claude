#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Vsd.Compiler.Simulation.Rules
{
    /// <summary>
    /// Small expression language used by `expr` conditions, variables, fee amounts and assignment expressions.
    /// <para>Literals: numbers, 'text' or "text", true, false, null, ISO durations (P6M, PT4H), [a, b].
    /// Paths: dotted names (form.activity.riskLevel, var.totalFee). Operators by precedence:
    /// <c>! not -</c> (unary), <c>* / %</c>, <c>+ -</c>, <c>&lt; &lt;= &gt; &gt;=</c>, <c>== != = &lt;&gt;</c>, <c>&amp;&amp; and</c>, <c>|| or</c>.
    /// No ternary; use if(cond, a, b).</para>
    /// <para>Functions: sum, min, max, avg, count, len, coalesce, now, today, addDays, addMonths, addYears,
    /// round, abs, lower, upper, contains, startsWith, endsWith, isEmpty, if.</para>
    /// Arithmetic with a null operand yields null. Date + duration and date - duration use plain calendar time.
    /// </summary>
    public static class RuleExpression
    {
        public static object? Evaluate(string expression, IRuleContext context)
        {
            if (string.IsNullOrWhiteSpace(expression)) throw new RuleException("Expression is empty.");
            var parser = new Parser(Tokenize(expression));
            var node = parser.ParseExpression();
            parser.ExpectEnd();
            return node.Eval(context);
        }

        /// <summary>Parses without evaluating; throws <see cref="RuleException"/> on syntax errors.</summary>
        public static void Validate(string expression)
        {
            var parser = new Parser(Tokenize(expression));
            parser.ParseExpression();
            parser.ExpectEnd();
        }

        /// <summary>Every dotted path referenced by the expression (function names excluded).</summary>
        public static List<string> ReferencedPaths(string expression)
        {
            var result = new List<string>();
            var tokens = Tokenize(expression);
            for (var i = 0; i < tokens.Count; i++)
            {
                var t = tokens[i];
                if (t.Kind != TokenKind.Ident) continue;
                if (i + 1 < tokens.Count && tokens[i + 1].Kind == TokenKind.Punct && tokens[i + 1].Text == "(") continue;
                if (IsKeyword(t.Text)) continue;
                IsoDuration d;
                if (IsoDuration.TryParse(t.Text, out d)) continue;
                if (!result.Contains(t.Text)) result.Add(t.Text);
            }
            return result;
        }

        private static bool IsKeyword(string s) =>
            s == "true" || s == "false" || s == "null" || s == "and" || s == "or" || s == "not";

        // ---------------------------------------------------------------- tokenizer

        private enum TokenKind { Number, String, Ident, Op, Punct, End }

        private sealed class Token
        {
            public TokenKind Kind;
            public string Text = "";
            public int Pos;
        }

        private static List<Token> Tokenize(string s)
        {
            var list = new List<Token>();
            var i = 0;
            while (i < s.Length)
            {
                var c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                var start = i;
                if (char.IsDigit(c) || (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1])))
                {
                    while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                    list.Add(new Token { Kind = TokenKind.Number, Text = s.Substring(start, i - start), Pos = start });
                    continue;
                }
                if (c == '\'' || c == '"')
                {
                    var sb = new StringBuilder();
                    i++;
                    while (i < s.Length && s[i] != c)
                    {
                        if (s[i] == '\\' && i + 1 < s.Length) i++;
                        sb.Append(s[i]);
                        i++;
                    }
                    if (i >= s.Length) throw new RuleException("Unterminated string at " + start + ".");
                    i++;
                    list.Add(new Token { Kind = TokenKind.String, Text = sb.ToString(), Pos = start });
                    continue;
                }
                if (char.IsLetter(c) || c == '_' || c == '$')
                {
                    while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_' || s[i] == '$' || s[i] == '.')) i++;
                    list.Add(new Token { Kind = TokenKind.Ident, Text = s.Substring(start, i - start).TrimEnd('.'), Pos = start });
                    continue;
                }
                var two = i + 1 < s.Length ? s.Substring(i, 2) : "";
                if (two == "&&" || two == "||" || two == "==" || two == "!=" || two == ">=" || two == "<=" || two == "<>")
                {
                    list.Add(new Token { Kind = TokenKind.Op, Text = two, Pos = start });
                    i += 2;
                    continue;
                }
                if ("+-*/%<>!=".IndexOf(c) >= 0)
                {
                    list.Add(new Token { Kind = TokenKind.Op, Text = c.ToString(), Pos = start });
                    i++;
                    continue;
                }
                if ("(),[]".IndexOf(c) >= 0)
                {
                    list.Add(new Token { Kind = TokenKind.Punct, Text = c.ToString(), Pos = start });
                    i++;
                    continue;
                }
                throw new RuleException("Unexpected character '" + c + "' at " + i + ".");
            }
            list.Add(new Token { Kind = TokenKind.End, Pos = s.Length });
            return list;
        }

        // ---------------------------------------------------------------- parser

        private sealed class Parser
        {
            private readonly List<Token> _t;
            private int _i;

            public Parser(List<Token> tokens) { _t = tokens; }

            private Token Peek => _t[_i];

            private bool IsOp(params string[] ops)
            {
                var t = Peek;
                if (t.Kind != TokenKind.Op && t.Kind != TokenKind.Ident) return false;
                foreach (var o in ops) if (t.Text == o) return true;
                return false;
            }

            private bool IsPunct(string p) => Peek.Kind == TokenKind.Punct && Peek.Text == p;

            private void Expect(string p)
            {
                if (!IsPunct(p)) throw new RuleException("Expected '" + p + "' at " + Peek.Pos + ".");
                _i++;
            }

            public void ExpectEnd()
            {
                if (Peek.Kind != TokenKind.End) throw new RuleException("Unexpected '" + Peek.Text + "' at " + Peek.Pos + ".");
            }

            public Node ParseExpression() => ParseOr();

            private Node ParseOr()
            {
                var left = ParseAnd();
                while (IsOp("||", "or")) { _i++; left = new Logical(left, ParseAnd(), false); }
                return left;
            }

            private Node ParseAnd()
            {
                var left = ParseEquality();
                while (IsOp("&&", "and")) { _i++; left = new Logical(left, ParseEquality(), true); }
                return left;
            }

            private Node ParseEquality()
            {
                var left = ParseRelational();
                while (IsOp("==", "!=", "=", "<>"))
                {
                    var op = _t[_i++].Text;
                    left = new Binary(op == "=" ? "==" : op == "<>" ? "!=" : op, left, ParseRelational());
                }
                return left;
            }

            private Node ParseRelational()
            {
                var left = ParseAdditive();
                while (IsOp("<", "<=", ">", ">=")) { var op = _t[_i++].Text; left = new Binary(op, left, ParseAdditive()); }
                return left;
            }

            private Node ParseAdditive()
            {
                var left = ParseMultiplicative();
                while (IsOp("+", "-")) { var op = _t[_i++].Text; left = new Binary(op, left, ParseMultiplicative()); }
                return left;
            }

            private Node ParseMultiplicative()
            {
                var left = ParseUnary();
                while (IsOp("*", "/", "%")) { var op = _t[_i++].Text; left = new Binary(op, left, ParseUnary()); }
                return left;
            }

            private Node ParseUnary()
            {
                if (IsOp("!", "not")) { _i++; return new Unary("!", ParseUnary()); }
                if (IsOp("-")) { _i++; return new Unary("-", ParseUnary()); }
                return ParsePrimary();
            }

            private Node ParsePrimary()
            {
                var t = Peek;
                switch (t.Kind)
                {
                    case TokenKind.Number:
                        _i++;
                        double d;
                        if (!double.TryParse(t.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                            throw new RuleException("Bad number '" + t.Text + "'.");
                        return new Literal(d);
                    case TokenKind.String:
                        _i++;
                        return new Literal(t.Text);
                    case TokenKind.Punct:
                        if (t.Text == "(")
                        {
                            _i++;
                            var inner = ParseExpression();
                            Expect(")");
                            return inner;
                        }
                        if (t.Text == "[")
                        {
                            _i++;
                            var items = new List<Node>();
                            if (!IsPunct("]"))
                            {
                                items.Add(ParseExpression());
                                while (IsPunct(",")) { _i++; items.Add(ParseExpression()); }
                            }
                            Expect("]");
                            return new ListNode(items);
                        }
                        break;
                    case TokenKind.Ident:
                        _i++;
                        if (t.Text == "true") return new Literal(true);
                        if (t.Text == "false") return new Literal(false);
                        if (t.Text == "null") return new Literal(null);
                        if (IsPunct("("))
                        {
                            _i++;
                            var args = new List<Node>();
                            if (!IsPunct(")"))
                            {
                                args.Add(ParseExpression());
                                while (IsPunct(",")) { _i++; args.Add(ParseExpression()); }
                            }
                            Expect(")");
                            return new Call(t.Text, args);
                        }
                        IsoDuration dur;
                        if (IsoDuration.TryParse(t.Text, out dur)) return new Literal(dur);
                        return new PathNode(t.Text);
                }
                throw new RuleException("Unexpected '" + (t.Kind == TokenKind.End ? "end of expression" : t.Text) + "' at " + t.Pos + ".");
            }
        }

        // ---------------------------------------------------------------- AST

        private abstract class Node
        {
            public abstract object? Eval(IRuleContext ctx);
        }

        private sealed class Literal : Node
        {
            private readonly object? _v;
            public Literal(object? v) { _v = v; }
            public override object? Eval(IRuleContext ctx) => _v;
        }

        private sealed class PathNode : Node
        {
            private readonly string _path;
            public PathNode(string path) { _path = path; }
            public override object? Eval(IRuleContext ctx) => RuleValues.Normalize(ctx.Resolve(_path));
        }

        private sealed class ListNode : Node
        {
            private readonly List<Node> _items;
            public ListNode(List<Node> items) { _items = items; }
            public override object? Eval(IRuleContext ctx)
            {
                var list = new List<object?>();
                foreach (var n in _items) list.Add(n.Eval(ctx));
                return list;
            }
        }

        private sealed class Logical : Node
        {
            private readonly Node _l, _r;
            private readonly bool _and;
            public Logical(Node l, Node r, bool and) { _l = l; _r = r; _and = and; }
            public override object? Eval(IRuleContext ctx)
            {
                var l = RuleValues.Truthy(_l.Eval(ctx));
                if (_and && !l) return false;
                if (!_and && l) return true;
                return RuleValues.Truthy(_r.Eval(ctx));
            }
        }

        private sealed class Unary : Node
        {
            private readonly string _op;
            private readonly Node _x;
            public Unary(string op, Node x) { _op = op; _x = x; }
            public override object? Eval(IRuleContext ctx)
            {
                var v = _x.Eval(ctx);
                if (_op == "!") return !RuleValues.Truthy(v);
                if (v == null) return null;
                double d;
                if (RuleValues.TryNumber(v, out d)) return -d;
                throw new RuleException("Cannot negate '" + RuleValues.Format(v) + "'.");
            }
        }

        private sealed class Binary : Node
        {
            private readonly string _op;
            private readonly Node _l, _r;
            public Binary(string op, Node l, Node r) { _op = op; _l = l; _r = r; }

            public override object? Eval(IRuleContext ctx)
            {
                var a = RuleValues.Normalize(_l.Eval(ctx));
                var b = RuleValues.Normalize(_r.Eval(ctx));
                int? c;
                switch (_op)
                {
                    case "==": return RuleValues.AreEqual(a, b);
                    case "!=": return !RuleValues.AreEqual(a, b);
                    case "<": c = RuleValues.Compare(a, b); return c.HasValue && c.Value < 0;
                    case "<=": c = RuleValues.Compare(a, b); return c.HasValue && c.Value <= 0;
                    case ">": c = RuleValues.Compare(a, b); return c.HasValue && c.Value > 0;
                    case ">=": c = RuleValues.Compare(a, b); return c.HasValue && c.Value >= 0;
                }
                if (a == null || b == null) return null;
                DateTime date;
                var dur = b as IsoDuration;
                if (dur != null && RuleValues.TryDate(a, out date))
                {
                    if (_op == "+") return dur.AddTo(date);
                    if (_op == "-") return IsoDuration.Parse((dur.Negative ? "" : "-") + dur.Text.TrimStart('-')).AddTo(date);
                }
                DateTime date2;
                if (_op == "-" && a is DateTime && RuleValues.TryDate(b, out date2)) return ((DateTime)a - date2).TotalDays;
                double x, y;
                var numeric = RuleValues.TryNumber(a, out x) & RuleValues.TryNumber(b, out y);
                if (_op == "+" && (!numeric || a is string || b is string))
                {
                    if (numeric && !(a is string && b is string)) return x + y;
                    return RuleValues.Format(a) + RuleValues.Format(b);
                }
                if (!numeric) throw new RuleException("Operator '" + _op + "' needs numbers, got '" + RuleValues.Format(a) + "' and '" + RuleValues.Format(b) + "'.");
                switch (_op)
                {
                    case "+": return x + y;
                    case "-": return x - y;
                    case "*": return x * y;
                    case "/": if (y == 0) throw new RuleException("Division by zero."); return x / y;
                    case "%": if (y == 0) throw new RuleException("Division by zero."); return x % y;
                }
                throw new RuleException("Unknown operator '" + _op + "'.");
            }
        }

        private sealed class Call : Node
        {
            private readonly string _name;
            private readonly List<Node> _args;
            public Call(string name, List<Node> args) { _name = name; _args = args; }

            private object? Arg(IRuleContext ctx, int i) => i < _args.Count ? RuleValues.Normalize(_args[i].Eval(ctx)) : null;

            private List<object?> Values(IRuleContext ctx)
            {
                // A single list argument is spread: sum(fees.amount) == sum(a, b, c).
                if (_args.Count == 1)
                {
                    var only = Arg(ctx, 0);
                    var list = only as List<object?>;
                    if (list != null) return list;
                    var single = new List<object?>();
                    if (only != null) single.Add(only);
                    return single;
                }
                var all = new List<object?>();
                for (var i = 0; i < _args.Count; i++) all.Add(Arg(ctx, i));
                return all;
            }

            private void Need(int min, int max)
            {
                if (_args.Count < min || _args.Count > max)
                    throw new RuleException(_name + "() takes " + (min == max ? min.ToString(CultureInfo.InvariantCulture) : min + "-" + max) + " argument(s).");
            }

            private static double Num(object? v, string fn)
            {
                double d;
                if (RuleValues.TryNumber(v, out d)) return d;
                throw new RuleException(fn + "() needs a number, got '" + RuleValues.Format(v) + "'.");
            }

            private static DateTime Date(object? v, string fn)
            {
                DateTime d;
                if (RuleValues.TryDate(v, out d)) return d;
                throw new RuleException(fn + "() needs a date, got '" + RuleValues.Format(v) + "'.");
            }

            public override object? Eval(IRuleContext ctx)
            {
                switch (_name)
                {
                    case "sum":
                    {
                        double total = 0;
                        foreach (var v in Values(ctx)) if (v != null) total += Num(v, _name);
                        return total;
                    }
                    case "avg":
                    {
                        double total = 0; var n = 0;
                        foreach (var v in Values(ctx)) if (v != null) { total += Num(v, _name); n++; }
                        return n == 0 ? (object?)null : total / n;
                    }
                    case "min":
                    case "max":
                    {
                        object? best = null;
                        foreach (var v in Values(ctx))
                        {
                            if (v == null) continue;
                            if (best == null) { best = v; continue; }
                            var c = RuleValues.Compare(v, best);
                            if (c.HasValue && (_name == "min" ? c.Value < 0 : c.Value > 0)) best = v;
                        }
                        return best;
                    }
                    case "count":
                    {
                        var n = 0;
                        foreach (var v in Values(ctx)) if (v != null) n++;
                        return (double)n;
                    }
                    case "len":
                    case "length":
                    {
                        Need(1, 1);
                        var v = Arg(ctx, 0);
                        if (v == null) return 0d;
                        var list = v as List<object?>;
                        return list != null ? list.Count : (double)RuleValues.Format(v).Length;
                    }
                    case "coalesce":
                        foreach (var n in _args)
                        {
                            var v = RuleValues.Normalize(n.Eval(ctx));
                            if (!RuleValues.IsEmpty(v)) return v;
                        }
                        return null;
                    case "now": Need(0, 0); return ctx.Now;
                    case "today": Need(0, 0); return ctx.Now.Date;
                    case "addDays":
                    case "addMonths":
                    case "addYears":
                    {
                        Need(2, 2);
                        var a = Arg(ctx, 0); var n = Arg(ctx, 1);
                        if (a == null || n == null) return null;
                        var d = Date(a, _name);
                        var k = Num(n, _name);
                        if (_name == "addDays") return d.AddDays(k);
                        if (_name == "addMonths") return d.AddMonths((int)k);
                        return d.AddYears((int)k);
                    }
                    case "round":
                    {
                        Need(1, 2);
                        var v = Arg(ctx, 0);
                        if (v == null) return null;
                        var digits = _args.Count > 1 ? (int)Num(Arg(ctx, 1), _name) : 0;
                        return Math.Round(Num(v, _name), digits, MidpointRounding.AwayFromZero);
                    }
                    case "abs":
                    {
                        Need(1, 1);
                        var v = Arg(ctx, 0);
                        return v == null ? null : (object)Math.Abs(Num(v, _name));
                    }
                    case "lower":
                    case "upper":
                    {
                        Need(1, 1);
                        var v = Arg(ctx, 0);
                        if (v == null) return null;
                        var s = RuleValues.Format(v);
                        return _name == "lower" ? s.ToLowerInvariant() : s.ToUpperInvariant();
                    }
                    case "contains": Need(2, 2); return RuleValues.Apply("contains", Arg(ctx, 0), Arg(ctx, 1));
                    case "startsWith": Need(2, 2); return RuleValues.Apply("startsWith", Arg(ctx, 0), Arg(ctx, 1));
                    case "endsWith": Need(2, 2); return RuleValues.Apply("endsWith", Arg(ctx, 0), Arg(ctx, 1));
                    case "isEmpty": Need(1, 1); return RuleValues.IsEmpty(Arg(ctx, 0));
                    case "if":
                    case "iif":
                        Need(3, 3);
                        return RuleValues.Truthy(Arg(ctx, 0)) ? Arg(ctx, 1) : Arg(ctx, 2);
                    default:
                        throw new RuleException("Unknown function '" + _name + "'.");
                }
            }
        }
    }
}
