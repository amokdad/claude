#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

// PORTABLE RULES CORE: this folder is source-linked into the net462 Dataverse plug-in (runtime/).
// Keep it BCL-only: no System.Text.Json, records, init accessors, tuples, ranges or .NET Core-only APIs.

namespace Vsd.Compiler.Simulation.Rules
{
    /// <summary>
    /// Value normalization and comparison semantics shared by the simulator and the Dataverse runtime.
    /// Normalized value types: null, bool, double, string, DateTime, IsoDuration, List&lt;object?&gt;.
    /// </summary>
    public static class RuleValues
    {
        /// <summary>Converts any CLR value into one of the normalized value types.</summary>
        public static object? Normalize(object? v)
        {
            if (v == null) return null;
            if (v is bool || v is double || v is string || v is DateTime || v is IsoDuration) return v;
            if (v is List<object?> already) return already;
            if (v is int i) return (double)i;
            if (v is long l) return (double)l;
            if (v is float f) return (double)f;
            if (v is decimal m) return (double)m;
            if (v is short s) return (double)s;
            if (v is byte b) return (double)b;
            if (v is DateTimeOffset dto) return dto.DateTime;
            if (v is Guid g) return g.ToString();
            if (v is Enum) return v.ToString();
            if (v is IEnumerable e && !(v is string))
            {
                var list = new List<object?>();
                foreach (var item in e) list.Add(Normalize(item));
                return list;
            }
            return v.ToString();
        }

        public static bool TryNumber(object? v, out double d)
        {
            d = 0;
            if (v is double x) { d = x; return true; }
            if (v is string s && s.Trim().Length > 0)
                return double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
            return false;
        }

        /// <summary>Parses ISO 8601 dates and date-times (e.g. 2026-12-02, 2026-12-02T09:00:00Z).</summary>
        public static bool TryDate(object? v, out DateTime d)
        {
            d = default(DateTime);
            if (v is DateTime x) { d = x; return true; }
            var s = v as string;
            if (s == null || s.Length < 10 || !char.IsDigit(s[0]) || s[4] != '-') return false;
            DateTimeOffset dto;
            if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out dto))
            {
                // Date-only strings and offsets: compare on the wall-clock value as written.
                d = s.Length == 10 ? dto.Date : dto.DateTime;
                return true;
            }
            return false;
        }

        public static bool IsEmpty(object? v)
        {
            if (v == null) return true;
            var s = v as string;
            if (s != null) return s.Trim().Length == 0;
            var list = v as List<object?>;
            if (list != null) return list.Count == 0;
            return false;
        }

        /// <summary>Truthiness used by `!`, `&amp;&amp;`, `||` and expression conditions.</summary>
        public static bool Truthy(object? v)
        {
            if (v == null) return false;
            if (v is bool b) return b;
            if (v is double d) return d != 0 && !double.IsNaN(d);
            var s = v as string;
            if (s != null) return s.Length > 0 && !string.Equals(s, "false", StringComparison.OrdinalIgnoreCase);
            var list = v as List<object?>;
            if (list != null) return list.Count > 0;
            return true;
        }

        /// <summary>
        /// eq semantics: null only equals null; numbers (and numeric strings) compare numerically; bools
        /// (and "true"/"false"); ISO dates as dates when both parse; otherwise ordinal, case-sensitive strings.
        /// </summary>
        public static bool AreEqual(object? a, object? b)
        {
            a = Normalize(a); b = Normalize(b);
            if (a == null || b == null) return a == null && b == null;
            if (a is bool || b is bool)
            {
                bool x, y;
                return TryBool(a, out x) && TryBool(b, out y) && x == y;
            }
            double na, nb;
            if ((a is double || b is double) && TryNumber(a, out na) && TryNumber(b, out nb)) return na == nb;
            DateTime da, db;
            if ((a is DateTime || b is DateTime) && TryDate(a, out da) && TryDate(b, out db)) return da == db;
            var la = a as List<object?>;
            var lb = b as List<object?>;
            if (la != null && lb != null)
            {
                if (la.Count != lb.Count) return false;
                for (var i = 0; i < la.Count; i++) if (!AreEqual(la[i], lb[i])) return false;
                return true;
            }
            if (TryNumber(a, out na) && TryNumber(b, out nb)) return na == nb;
            if (TryDate(a, out da) && TryDate(b, out db)) return da == db;
            return string.Equals(Format(a), Format(b), StringComparison.Ordinal);
        }

        /// <summary>Ordering for gt/ge/lt/le. Returns null when either side is null or the values are not comparable.</summary>
        public static int? Compare(object? a, object? b)
        {
            a = Normalize(a); b = Normalize(b);
            if (a == null || b == null) return null;
            double na, nb;
            if (TryNumber(a, out na) && TryNumber(b, out nb)) return na.CompareTo(nb);
            DateTime da, db;
            if (TryDate(a, out da) && TryDate(b, out db)) return da.CompareTo(db);
            if (a is IsoDuration || b is IsoDuration) return null;
            if (a is string && b is string) return string.CompareOrdinal((string)a, (string)b);
            return null;
        }

        private static bool TryBool(object v, out bool b)
        {
            b = false;
            if (v is bool x) { b = x; return true; }
            var s = v as string;
            if (s != null && bool.TryParse(s.Trim(), out b)) return true;
            return false;
        }

        private static List<object?> AsList(object? v)
        {
            var list = v as List<object?>;
            if (list != null) return list;
            var s = v as string;
            if (s != null && s.IndexOf(',') >= 0)
            {
                list = new List<object?>();
                foreach (var part in s.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) list.Add(part.Trim());
                return list;
            }
            list = new List<object?>();
            if (v != null) list.Add(v);
            return list;
        }

        private static bool InList(object? left, object? right)
        {
            var options = AsList(right);
            var leftList = left as List<object?>;
            if (leftList != null)
            {
                foreach (var l in leftList) foreach (var o in options) if (AreEqual(l, o)) return true;
                return false;
            }
            foreach (var o in options) if (AreEqual(left, o)) return true;
            return false;
        }

        /// <summary>Applies a compare operator (schema names: eq, ne, gt, ge, lt, le, in, notIn, contains, startsWith, endsWith, isEmpty, isNotEmpty, between, matches).</summary>
        public static bool Apply(string op, object? left, object? right)
        {
            left = Normalize(left); right = Normalize(right);
            int? c;
            switch (op)
            {
                case "eq": return AreEqual(left, right);
                case "ne": return !AreEqual(left, right);
                case "gt": c = Compare(left, right); return c.HasValue && c.Value > 0;
                case "ge": c = Compare(left, right); return c.HasValue && c.Value >= 0;
                case "lt": c = Compare(left, right); return c.HasValue && c.Value < 0;
                case "le": c = Compare(left, right); return c.HasValue && c.Value <= 0;
                case "in": return InList(left, right);
                case "notIn": return !InList(left, right);
                case "contains":
                {
                    var list = left as List<object?>;
                    if (list != null) { foreach (var x in list) if (AreEqual(x, right)) return true; return false; }
                    if (left == null || right == null) return false;
                    return Format(left).IndexOf(Format(right), StringComparison.Ordinal) >= 0;
                }
                case "startsWith":
                    return left != null && right != null && Format(left).StartsWith(Format(right), StringComparison.Ordinal);
                case "endsWith":
                    return left != null && right != null && Format(left).EndsWith(Format(right), StringComparison.Ordinal);
                case "isEmpty": return IsEmpty(left);
                case "isNotEmpty": return !IsEmpty(left);
                case "between":
                {
                    var range = right as List<object?>;
                    if (range == null || range.Count != 2) return false;
                    var lo = Compare(left, range[0]);
                    var hi = Compare(left, range[1]);
                    return lo.HasValue && hi.HasValue && lo.Value >= 0 && hi.Value <= 0;
                }
                case "matches":
                    if (left == null || right == null) return false;
                    return Regex.IsMatch(Format(left), Format(right), RegexOptions.None, TimeSpan.FromSeconds(1));
                default:
                    throw new RuleException("Unknown operator '" + op + "'.");
            }
        }

        /// <summary>Invariant, human-readable rendering used in traces and string comparisons.</summary>
        public static string Format(object? v)
        {
            v = Normalize(v);
            if (v == null) return "null";
            if (v is bool b) return b ? "true" : "false";
            if (v is double d) return d.ToString("0.############", CultureInfo.InvariantCulture);
            if (v is DateTime dt)
                return dt.TimeOfDay == TimeSpan.Zero
                    ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : dt.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            var list = v as List<object?>;
            if (list != null)
            {
                var sb = new StringBuilder("[");
                for (var i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(Format(list[i]));
                }
                return sb.Append(']').ToString();
            }
            return v.ToString() ?? "";
        }
    }

    /// <summary>Raised for malformed rules (unknown operator, bad expression). Callers treat the rule as false and report the message.</summary>
    public class RuleException : Exception
    {
        public RuleException(string message) : base(message) { }
    }
}
