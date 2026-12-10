using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Vsd.Runtime.Engine.Json;

namespace Vsd.Runtime.Engine.Rules
{
    /// <summary>
    /// Evaluates the schema's recursive Condition shape:
    /// <c>{op: and|or|not, conditions}</c>, <c>{op: compare, left, operator, right | rightRef}</c>,
    /// <c>{op: expr, expression}</c>, <c>{op: always}</c>. A null condition is true.
    /// </summary>
    public static class ConditionEvaluator
    {
        public static bool Evaluate(Dictionary<string, object> condition, IRuleContext ctx)
        {
            if (condition == null) return true;
            var op = J.Str(condition, "op") ?? "compare";
            var children = J.Arr(condition, "conditions").OfType<Dictionary<string, object>>();
            switch (op)
            {
                case "and": return children.All(c => Evaluate(c, ctx));
                case "or": return children.Any(c => Evaluate(c, ctx));
                case "not": return !children.All(c => Evaluate(c, ctx));
                case "always": return true;
                case "expr": return RuleValues.Truthy(RuleExpression.Evaluate(J.Str(condition, "expression"), ctx));
                case "compare": return Compare(condition, ctx);
                default: throw new FormatException("Unknown condition op '" + op + "'");
            }
        }

        private static bool Compare(Dictionary<string, object> c, IRuleContext ctx)
        {
            var left = ctx.Resolve(J.Str(c, "left"));
            object right;
            var rightRef = J.Str(c, "rightRef");
            var rawRight = J.Get(c, "right");
            if (rightRef != null) right = ctx.Resolve(rightRef);
            else if (rawRight is Dictionary<string, object> refObj && refObj.ContainsKey("ref")) right = ctx.Resolve(J.Str(refObj, "ref"));
            else right = rawRight;
            return Apply(J.Str(c, "operator") ?? "eq", left, right);
        }

        public static bool Apply(string op, object left, object right)
        {
            switch (op)
            {
                case "eq": return RuleValues.AreEqual(left, right);
                case "ne": return !RuleValues.AreEqual(left, right);
                case "gt": return RuleValues.Compare(left, right) > 0;
                case "ge": return RuleValues.Compare(left, right) >= 0;
                case "lt": return RuleValues.Compare(left, right) < 0;
                case "le": return RuleValues.Compare(left, right) <= 0;
                case "in": return In(left, right);
                case "notIn": return !In(left, right);
                case "contains": return ContainsValue(left, right);
                case "startsWith":
                    return left is string ls && right != null && ls.StartsWith(RuleValues.ToText(right), StringComparison.Ordinal);
                case "endsWith":
                    return left is string le && right != null && le.EndsWith(RuleValues.ToText(right), StringComparison.Ordinal);
                case "isEmpty": return RuleValues.IsEmpty(left);
                case "isNotEmpty": return !RuleValues.IsEmpty(left);
                case "between":
                {
                    var bounds = RuleValues.Items(right).ToList();
                    if (bounds.Count != 2) return false;
                    return RuleValues.Compare(left, bounds[0]) >= 0 && RuleValues.Compare(left, bounds[1]) <= 0;
                }
                case "matches":
                    return left != null && right != null && Regex.IsMatch(RuleValues.ToText(left), RuleValues.ToText(right), RegexOptions.None, TimeSpan.FromSeconds(1));
                default: throw new FormatException("Unknown operator '" + op + "'");
            }
        }

        private static bool In(object left, object right)
        {
            var options = RuleValues.Items(right).ToList();
            if (RuleValues.IsList(left)) return RuleValues.Items(left).Any(l => options.Any(o => RuleValues.AreEqual(l, o)));
            return options.Any(o => RuleValues.AreEqual(left, o));
        }

        public static bool ContainsValue(object container, object value)
        {
            if (container == null) return false;
            if (container is string s) return value != null && s.IndexOf(RuleValues.ToText(value), StringComparison.Ordinal) >= 0;
            return RuleValues.Items(container).Any(i => RuleValues.AreEqual(i, value));
        }
    }
}
