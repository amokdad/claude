using System;
using System.Collections.Generic;
using System.Linq;
using Vsd.Runtime.Engine.Engine;
using Vsd.Runtime.Engine.Json;
using Vsd.Runtime.Engine.Rules;
using Vsd.Runtime.Engine.State;
using Vsd.Runtime.Tests.Fakes;

namespace Vsd.Runtime.Tests
{
    public class RuleTests
    {
        private sealed class MapContext : IRuleContext
        {
            private readonly Dictionary<string, object> _values;

            public MapContext(Dictionary<string, object> values) { _values = values; }

            public object Resolve(string path) => path != null && _values.TryGetValue(path, out var v) ? v : null;

            public DateTime NowUtc => new DateTime(2026, 12, 7, 6, 0, 0, DateTimeKind.Utc);
            public DateTime Now => NowUtc;
        }

        private static bool Eval(string conditionJson, Dictionary<string, object> values = null)
        {
            var condition = (Dictionary<string, object>)JsonValue.Parse(conditionJson);
            return ConditionEvaluator.Evaluate(condition, new MapContext(values ?? new Dictionary<string, object>()));
        }

        [Theory]
        [InlineData("eq", 5.0, 5.0, true)]
        [InlineData("eq", "5", 5.0, true)]
        [InlineData("eq", "North", "north", false)]
        [InlineData("ne", "North", "South", true)]
        [InlineData("gt", 3001.0, 3000.0, true)]
        [InlineData("gt", null, 3000.0, false)]
        [InlineData("lt", null, 3000.0, false)]
        [InlineData("le", 3.0, 3.0, true)]
        [InlineData("ge", "2026-12-08", "2026-12-07T23:00:00Z", true)]
        [InlineData("startsWith", "TL-1001", "TL-", true)]
        [InlineData("endsWith", "TL-1001", "01", true)]
        [InlineData("contains", "renewal", "new", true)]
        [InlineData("matches", "TL-1001", "^TL-\\d{4}$", true)]
        [InlineData("isEmpty", "  ", null, true)]
        [InlineData("isNotEmpty", "x", null, true)]
        [InlineData("eq", null, null, true)]
        [InlineData("eq", true, "true", true)]
        public void Compare_operators(string op, object left, object right, bool expected)
        {
            Assert.Equal(expected, ConditionEvaluator.Apply(op, left, right));
        }

        [Fact]
        public void In_notIn_and_between()
        {
            var statuses = new List<object> { "active", "expired" };
            Assert.True(ConditionEvaluator.Apply("in", "active", statuses));
            Assert.False(ConditionEvaluator.Apply("in", "cancelled", statuses));
            Assert.True(ConditionEvaluator.Apply("notIn", "cancelled", statuses));
            // A list on the left (user.roles) matches when any element is in the right list.
            Assert.True(ConditionEvaluator.Apply("in", new List<object> { "reviewer", "manager" }, new List<object> { "manager" }));
            Assert.True(ConditionEvaluator.Apply("between", 5.0, new List<object> { 1.0, 5.0 }));
            Assert.False(ConditionEvaluator.Apply("between", 6.0, new List<object> { 1.0, 5.0 }));
        }

        [Fact]
        public void Groups_and_empty_groups()
        {
            Assert.True(Eval("{\"op\":\"and\",\"conditions\":[]}"));
            Assert.False(Eval("{\"op\":\"or\",\"conditions\":[]}"));
            Assert.True(Eval("{\"op\":\"always\"}"));
            // not = negation of AND of its children
            Assert.True(Eval("{\"op\":\"not\",\"conditions\":[{\"op\":\"compare\",\"left\":\"a\",\"operator\":\"eq\",\"right\":1},{\"op\":\"always\"}]}",
                new Dictionary<string, object> { ["a"] = 2.0 }));
        }

        [Fact]
        public void Right_side_references()
        {
            var values = new Dictionary<string, object> { ["form.paid"] = 100.0, ["var.due"] = 100.0 };
            Assert.True(Eval("{\"op\":\"compare\",\"left\":\"form.paid\",\"operator\":\"ge\",\"rightRef\":\"var.due\"}", values));
            Assert.True(Eval("{\"op\":\"compare\",\"left\":\"form.paid\",\"operator\":\"eq\",\"right\":{\"ref\":\"var.due\"}}", values));
        }

        [Theory]
        [InlineData("1 + 2 * 3", 7.0)]
        [InlineData("(1 + 2) * 3", 9.0)]
        [InlineData("10 % 4", 2.0)]
        [InlineData("-2 + 5", 3.0)]
        [InlineData("sum(1, 2, 3)", 6.0)]
        [InlineData("max(4, 9) - min(4, 9)", 5.0)]
        [InlineData("round(2.345, 2)", 2.35)]
        [InlineData("len('abc')", 3.0)]
        public void Expression_arithmetic(string expr, double expected)
        {
            Assert.Equal(expected, (double)RuleExpression.Evaluate(expr, new MapContext(new Dictionary<string, object>())), 6);
        }

        [Fact]
        public void Expression_logic_dates_and_durations()
        {
            var ctx = new MapContext(new Dictionary<string, object>
            {
                ["form.activity.riskLevel"] = "high",
                ["form.premisesChanged"] = false,
                ["case.expiry"] = "2027-01-31T00:00:00Z",
            });
            Assert.Equal(true, RuleExpression.Evaluate("form.activity.riskLevel == 'high' || form.premisesChanged == true", ctx));
            Assert.Equal(false, RuleExpression.Evaluate("!(1 < 2) && true", ctx));
            Assert.Equal(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), RuleExpression.Evaluate("case.expiry - P30D", ctx));
            Assert.Equal(new DateTime(2027, 6, 7), RuleExpression.Evaluate("today() + P6M", ctx));
            Assert.Equal(new DateTime(2029, 1, 31, 0, 0, 0, DateTimeKind.Utc), RuleExpression.Evaluate("addYears(case.expiry, 2)", ctx));
            Assert.Equal("ab", RuleExpression.Evaluate("'a' + 'b'", ctx));
            Assert.Null(RuleExpression.Evaluate("5 / 0", ctx));
        }

        [Fact]
        public void Sample_variables_and_decision_condition()
        {
            var model = Samples.TradeLicense();
            CaseRuleContext Ctx(string region, double years, string risk)
            {
                var state = new CaseState { CaseId = "c1" };
                foreach (var kv in Samples.Data(region, years, risk)) state.Data[kv.Key] = kv.Value;
                return new CaseRuleContext(state, model, "uOmar", Host.Monday10Dubai);
            }

            // totalFee = sum(fees.amount): renewal 1500/year + knowledge 10 (+750 surcharge when high risk)
            Assert.Equal(1510.0, Ctx("North", 1, "low").Resolve("var.totalFee"));
            Assert.Equal(4510.0, Ctx("North", 3, "low").Resolve("var.totalFee"));
            Assert.Equal(2260.0, Ctx("North", 1, "high").Resolve("var.totalFee"));
            Assert.Equal("South", Ctx("South", 1, "low").Resolve("var.region"));
            Assert.Equal(new List<object> { "reviewer" }, Ctx("North", 1, "low").Resolve("user.roles"));

            var t6 = model.Transitions.Single(t => t.Id == "t6").Condition;
            Assert.False(ConditionEvaluator.Evaluate(t6, Ctx("North", 1, "low")));
            Assert.True(ConditionEvaluator.Evaluate(t6, Ctx("North", 3, "low")));   // North and >= 3 years
            Assert.False(ConditionEvaluator.Evaluate(t6, Ctx("South", 3, "low")));
            Assert.True(ConditionEvaluator.Evaluate(t6, Ctx("South", 1, "high"))); // needsInspection

            var level2 = model.ApprovalPolicies["apRenewal"].Levels.Single(l => l.Id == "l2").When;
            Assert.False(ConditionEvaluator.Evaluate(level2, Ctx("North", 1, "low")));
            Assert.True(ConditionEvaluator.Evaluate(level2, Ctx("North", 3, "low")));
        }

        [Fact]
        public void Json_round_trip()
        {
            const string json = "{\"a\":[1,2.5,-3e2],\"b\":{\"c\":\"x\\\"y\\u00e9\"},\"d\":true,\"e\":null}";
            var parsed = JsonValue.Parse(json);
            Assert.Equal(json.Replace("\\u00e9", "é").Replace("-3e2", "-300"), JsonValue.Write(parsed));
            Assert.Throws<FormatException>(() => JsonValue.Parse("{\"a\":}"));
        }
    }
}
