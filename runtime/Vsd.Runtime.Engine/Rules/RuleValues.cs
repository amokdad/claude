using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Vsd.Runtime.Engine.Rules
{
    /// <summary>Resolves rule paths (form.*, var.*, case.*, step.&lt;id&gt;.*, user.*) for evaluation.</summary>
    public interface IRuleContext
    {
        object Resolve(string path);
        DateTime NowUtc { get; }
    }

    /// <summary>
    /// Value normalisation and comparison shared by conditions and expressions. Semantics (kept identical
    /// to the designer simulator, see runtime/docs/semantics.md):
    /// numbers and numeric strings compare numerically; bools by value; ISO dates as dates when both parse;
    /// otherwise strings compare ordinal, case-sensitive. null equals only null.
    /// </summary>
    public static class RuleValues
    {
        public static object Normalize(object v)
        {
            switch (v)
            {
                case null: return null;
                case int i: return (double)i;
                case long l: return (double)l;
                case float f: return (double)f;
                case decimal m: return (double)m;
                case short s: return (double)s;
                case DateTimeOffset dto: return dto.UtcDateTime;
                case Guid g: return g.ToString();
                default: return v;
            }
        }

        public static bool TryNumber(object v, out double d)
        {
            v = Normalize(v);
            if (v is double x) { d = x; return true; }
            if (v is string s && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return true;
            d = 0;
            return false;
        }

        public static bool TryDate(object v, out DateTime d)
        {
            v = Normalize(v);
            if (v is DateTime dt) { d = dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : dt; return true; }
            if (v is string s && s.Length >= 10 && char.IsDigit(s[0]) && s[4] == '-' &&
                DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d))
                return true;
            d = default(DateTime);
            return false;
        }

        public static bool IsList(object v) => v is IList && !(v is string);

        public static IEnumerable<object> Items(object v)
        {
            if (v is IEnumerable e && !(v is string)) return e.Cast<object>();
            return new[] { v };
        }

        public static bool IsEmpty(object v)
        {
            v = Normalize(v);
            if (v == null) return true;
            if (v is string s) return s.Trim().Length == 0;
            if (v is ICollection c) return c.Count == 0;
            return false;
        }

        public static bool Truthy(object v)
        {
            v = Normalize(v);
            switch (v)
            {
                case null: return false;
                case bool b: return b;
                case double d: return d != 0 && !double.IsNaN(d);
                case string s: return s.Length > 0 && !string.Equals(s, "false", StringComparison.OrdinalIgnoreCase);
                case ICollection c: return c.Count > 0;
                default: return true;
            }
        }

        public static bool AreEqual(object a, object b)
        {
            a = Normalize(a);
            b = Normalize(b);
            if (a == null || b == null) return a == null && b == null;
            if (a is bool ab) return b is bool bb ? ab == bb : (b is string bs && bool.TryParse(bs, out var pb) && pb == ab);
            if (b is bool) return AreEqual(b, a);
            if ((a is double || b is double) && TryNumber(a, out var na) && TryNumber(b, out var nb)) return na.Equals(nb);
            if ((a is DateTime || b is DateTime || a is string) && TryDate(a, out var da) && TryDate(b, out var db)) return da == db;
            return string.Equals(ToText(a), ToText(b), StringComparison.Ordinal);
        }

        /// <summary>Orders two non-null values. Returns null when they are not comparable.</summary>
        public static int? Compare(object a, object b)
        {
            a = Normalize(a);
            b = Normalize(b);
            if (a == null || b == null) return null;
            if (TryNumber(a, out var na) && TryNumber(b, out var nb)) return na.CompareTo(nb);
            if (TryDate(a, out var da) && TryDate(b, out var db)) return da.CompareTo(db);
            if (a is bool || b is bool) return null;
            return string.CompareOrdinal(ToText(a), ToText(b));
        }

        public static string ToText(object v)
        {
            v = Normalize(v);
            switch (v)
            {
                case null: return null;
                case string s: return s;
                case bool b: return b ? "true" : "false";
                case double d: return d.ToString("R", CultureInfo.InvariantCulture);
                case DateTime dt: return dt.ToString("o", CultureInfo.InvariantCulture);
                default: return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
        }
    }
}
