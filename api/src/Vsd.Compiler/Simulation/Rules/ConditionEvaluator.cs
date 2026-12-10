#nullable enable
using System;
using System.Collections.Generic;

namespace Vsd.Compiler.Simulation.Rules
{
    /// <summary>Supplies values for rule paths (form.*, var.*, case.*, step.&lt;id&gt;.*, user.*). Missing paths resolve to null.</summary>
    public interface IRuleContext
    {
        object? Resolve(string path);

        /// <summary>Current time as wall-clock time in the case calendar; backs now() and today().</summary>
        DateTime Now { get; }
    }

    /// <summary>
    /// Neutral condition model (mirrors the schema's recursive Condition). Host code maps its own JSON
    /// into this shape. <see cref="Right"/> must already be normalized (see <see cref="RuleValues.Normalize"/>).
    /// </summary>
    public sealed class RuleCondition
    {
        /// <summary>and | or | not | compare | expr | always</summary>
        public string Op { get; set; } = "always";
        public List<RuleCondition>? Conditions { get; set; }
        public string? Left { get; set; }
        public string? Operator { get; set; }
        public object? Right { get; set; }
        /// <summary>Path whose value is the right-hand side. Also accepted as Right = {"ref": path} by host mappers.</summary>
        public string? RightRef { get; set; }
        public string? Expression { get; set; }
        public string? Description { get; set; }
    }

    /// <summary>Evaluation result with the actual values seen, so a trace can explain why a rule matched.</summary>
    public sealed class RuleTrace
    {
        public string Op { get; set; } = "";
        public bool Result { get; set; }
        public string? Left { get; set; }
        public string? Operator { get; set; }
        public object? Actual { get; set; }
        public object? Expected { get; set; }
        public string? RightRef { get; set; }
        public string? Expression { get; set; }
        public string? Description { get; set; }
        public string? Error { get; set; }
        public List<RuleTrace>? Children { get; set; }

        /// <summary>One-line English rendering, e.g. "var.region (North) eq North → true".</summary>
        public string Text { get; set; } = "";
    }

    /// <summary>
    /// Evaluates <see cref="RuleCondition"/> trees. Semantics: and([]) = true, or([]) = false,
    /// not = negation of the AND of its children, always = true, compare uses <see cref="RuleValues.Apply"/>,
    /// expr uses <see cref="RuleExpression"/> and its truthiness. Errors make the node false and are reported.
    /// </summary>
    public static class ConditionEvaluator
    {
        public static bool IsTrue(RuleCondition? condition, IRuleContext context) => Evaluate(condition, context).Result;

        public static RuleTrace Evaluate(RuleCondition? condition, IRuleContext context)
        {
            if (condition == null) return new RuleTrace { Op = "always", Result = true, Text = "always → true" };
            var op = condition.Op ?? "always";
            var trace = new RuleTrace { Op = op, Description = condition.Description };
            try
            {
                switch (op)
                {
                    case "always":
                        trace.Result = true;
                        trace.Text = "always → true";
                        break;
                    case "and":
                    case "or":
                    case "not":
                    {
                        trace.Children = new List<RuleTrace>();
                        var all = true;
                        var any = false;
                        // Children are all evaluated (no short-circuit) so the trace shows every actual value.
                        if (condition.Conditions != null)
                            foreach (var child in condition.Conditions)
                            {
                                var t = Evaluate(child, context);
                                trace.Children.Add(t);
                                all &= t.Result;
                                any |= t.Result;
                            }
                        trace.Result = op == "and" ? all : op == "or" ? any : !all;
                        trace.Text = op + "(" + trace.Children.Count + ") → " + Bool(trace.Result);
                        break;
                    }
                    case "compare":
                    {
                        if (string.IsNullOrEmpty(condition.Left)) throw new RuleException("compare needs 'left'.");
                        var oper = string.IsNullOrEmpty(condition.Operator) ? "eq" : condition.Operator!;
                        var actual = RuleValues.Normalize(context.Resolve(condition.Left!));
                        var expected = condition.RightRef != null
                            ? RuleValues.Normalize(context.Resolve(condition.RightRef))
                            : RuleValues.Normalize(condition.Right);
                        trace.Left = condition.Left;
                        trace.Operator = oper;
                        trace.Actual = actual;
                        trace.Expected = expected;
                        trace.RightRef = condition.RightRef;
                        trace.Result = RuleValues.Apply(oper, actual, expected);
                        var rhs = oper == "isEmpty" || oper == "isNotEmpty"
                            ? ""
                            : " " + (condition.RightRef != null ? condition.RightRef + " (" + RuleValues.Format(expected) + ")" : RuleValues.Format(expected));
                        trace.Text = condition.Left + " (" + RuleValues.Format(actual) + ") " + oper + rhs + " → " + Bool(trace.Result);
                        break;
                    }
                    case "expr":
                    {
                        trace.Expression = condition.Expression;
                        var value = RuleExpression.Evaluate(condition.Expression ?? "", context);
                        trace.Actual = value;
                        trace.Result = RuleValues.Truthy(value);
                        trace.Text = condition.Expression + " → " + Bool(trace.Result);
                        break;
                    }
                    default:
                        throw new RuleException("Unknown condition op '" + op + "'.");
                }
            }
            catch (RuleException ex)
            {
                trace.Result = false;
                trace.Error = ex.Message;
                trace.Text = "error: " + ex.Message + " → false";
            }
            catch (ArgumentException ex)
            {
                trace.Result = false;
                trace.Error = ex.Message;
                trace.Text = "error: " + ex.Message + " → false";
            }
            return trace;
        }

        private static string Bool(bool b) => b ? "true" : "false";
    }
}
