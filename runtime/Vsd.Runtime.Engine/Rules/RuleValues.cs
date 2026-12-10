using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Shared = Vsd.Compiler.Simulation.Rules;

// The rule semantics (values, operators, conditions, expressions) live in the designer's portable rules core,
// api/src/Vsd.Compiler/Simulation/Rules/*.cs, which is source-linked into this assembly (see the csproj).
// This file only adapts the runtime's JSON dictionaries to that core, so the simulator and the
// Dataverse runtime always evaluate a rule the same way.

namespace Vsd.Runtime.Engine.Rules
{
    /// <summary>Resolves rule paths (form.*, var.*, case.*, step.&lt;id&gt;.*, user.*) for evaluation.</summary>
    public interface IRuleContext : Shared.IRuleContext
    {
        DateTime NowUtc { get; }
    }

    /// <summary>Evaluates the schema's recursive Condition shape with the shared rules core. A null condition is true; a malformed one is false.</summary>
    public static class ConditionEvaluator
    {
        public static bool Evaluate(Dictionary<string, object> condition, IRuleContext ctx)
            => condition == null || Shared.ConditionEvaluator.IsTrue(ToRule(condition), ctx);

        /// <summary>Same as <see cref="Evaluate"/> but returns the trace with the actual values seen.</summary>
        public static Shared.RuleTrace Trace(Dictionary<string, object> condition, IRuleContext ctx)
            => Shared.ConditionEvaluator.Evaluate(condition == null ? null : ToRule(condition), ctx);

        public static bool Apply(string op, object left, object right)
        {
            try { return Shared.RuleValues.Apply(op, Shared.RuleValues.Normalize(left), Shared.RuleValues.Normalize(right)); }
            catch (Shared.RuleException) { return false; }
        }

        public static bool ContainsValue(object container, object value) => Apply("contains", container, value);

        /// <summary>Runtime JSON (Dictionary/List) → shared condition model. Right may be written as {"ref": path}.</summary>
        public static Shared.RuleCondition ToRule(Dictionary<string, object> c)
        {
            if (c == null) return null;
            var rule = new Shared.RuleCondition
            {
                Op = Str(c, "op") ?? "compare",
                Left = Str(c, "left"),
                Operator = Str(c, "operator"),
                RightRef = Str(c, "rightRef"),
                Expression = Str(c, "expression"),
                Description = Str(c, "description"),
            };
            if (c.TryGetValue("conditions", out var children) && children is IEnumerable list && !(children is string))
                rule.Conditions = list.OfType<Dictionary<string, object>>().Select(ToRule).ToList();
            c.TryGetValue("right", out var right);
            if (right is Dictionary<string, object> refObj && refObj.TryGetValue("ref", out var r) && r is string refPath)
            {
                if (rule.RightRef == null) rule.RightRef = refPath;
                right = null;
            }
            rule.Right = Shared.RuleValues.Normalize(right);
            return rule;
        }

        private static string Str(Dictionary<string, object> d, string key)
            => d.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>Expression language (variables, fee amounts, expr conditions, updateField, mappings) via the shared core.</summary>
    public static class RuleExpression
    {
        /// <summary>Evaluates an expression. Empty expressions and rule errors (bad syntax, division by zero) yield null.</summary>
        public static object Evaluate(string expression, IRuleContext ctx)
        {
            if (string.IsNullOrWhiteSpace(expression)) return null;
            try { return Utc(Shared.RuleExpression.Evaluate(expression, ctx)); }
            catch (Shared.RuleException) { return null; }
            catch (ArgumentException) { return null; }
        }

        // The runtime keeps every date in UTC; the shared core returns calendar dates without a kind.
        private static object Utc(object v) => v is DateTime dt && dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : v;
    }

    /// <summary>
    /// Value helpers. Equality, ordering, emptiness and truthiness come from the shared core; ToText and TryDate
    /// are the runtime's storage conversions (round-trip text, UTC dates) used when writing Dataverse columns.
    /// </summary>
    public static class RuleValues
    {
        public static object Normalize(object v) => Shared.RuleValues.Normalize(v);

        public static bool TryNumber(object v, out double d) => Shared.RuleValues.TryNumber(Normalize(v), out d);

        public static bool TryDate(object v, out DateTime d)
        {
            if (v is DateTimeOffset dto) { d = dto.UtcDateTime; return true; }
            if (v is DateTime dt) { d = dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : DateTime.SpecifyKind(dt, DateTimeKind.Utc); return true; }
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

        public static bool IsEmpty(object v) => Shared.RuleValues.IsEmpty(Normalize(v));

        public static bool Truthy(object v) => Shared.RuleValues.Truthy(Normalize(v));

        public static bool AreEqual(object a, object b) => Shared.RuleValues.AreEqual(a, b);

        public static int? Compare(object a, object b) => Shared.RuleValues.Compare(a, b);

        public static string ToText(object v)
        {
            v = Normalize(v);
            switch (v)
            {
                case null: return null;
                case string s: return s;
                case bool b: return b ? "true" : "false";
                case double d: return d.ToString("R", CultureInfo.InvariantCulture);
                // The runtime works in UTC; the shared core returns dates without a kind.
                case DateTime dt: return (dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime()).ToString("o", CultureInfo.InvariantCulture);
                default: return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
        }
    }
}
