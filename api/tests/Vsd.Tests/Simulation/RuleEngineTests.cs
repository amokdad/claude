using System.Text.Json.Nodes;
using Vsd.Compiler.Simulation;
using Vsd.Compiler.Simulation.Rules;

namespace Vsd.Tests.Simulation;

/// <summary>Semantics of the portable rules core. The Dataverse runtime source-links the same files.</summary>
public class RuleEngineTests
{
    private sealed class Ctx(Dictionary<string, object?> values) : IRuleContext
    {
        public object? Resolve(string path) => values.TryGetValue(path, out var v) ? v : null;
        public DateTime Now { get; set; } = new(2026, 12, 7, 9, 0, 0);
    }

    private static Ctx C(params (string, object?)[] values) => new(values.ToDictionary(v => v.Item1, v => v.Item2));

    private static RuleCondition Cmp(string left, string op, object? right) =>
        new() { Op = "compare", Left = left, Operator = op, Right = RuleValues.Normalize(right) };

    [Theory]
    [InlineData("eq", 3, "3", true)]          // numeric string equals number
    [InlineData("eq", "North", "north", false)] // ordinal, case-sensitive
    [InlineData("ne", "North", "South", true)]
    [InlineData("gt", 3500, 3000, true)]
    [InlineData("gt", null, 3000, false)]      // null never orders
    [InlineData("le", 60, 60, true)]
    [InlineData("eq", null, null, true)]
    [InlineData("eq", 0, null, false)]
    [InlineData("eq", true, "true", true)]
    [InlineData("startsWith", "REN-2026", "REN", true)]
    [InlineData("endsWith", "file.pdf", ".pdf", true)]
    [InlineData("contains", "trading", "rad", true)]
    [InlineData("matches", "+971501234567", "^\\+9715\\d{8}$", true)]
    [InlineData("isEmpty", "  ", null, true)]
    [InlineData("isNotEmpty", "x", null, true)]
    [InlineData("gt", "2026-12-10", "2026-12-02", true)] // ISO dates compare as dates
    public void Compare_operators(string op, object? left, object? right, bool expected)
    {
        var trace = ConditionEvaluator.Evaluate(Cmp("x", op, right), C(("x", left)));
        Assert.Equal(expected, trace.Result);
        Assert.Null(trace.Error);
    }

    [Fact]
    public void In_between_and_lists()
    {
        var ctx = C(("status", "expired"), ("tags", new List<object?> { "a", "b" }), ("n", 5.0));
        Assert.True(ConditionEvaluator.IsTrue(Cmp("status", "in", new List<object?> { "active", "expired" }), ctx));
        Assert.True(ConditionEvaluator.IsTrue(Cmp("status", "notIn", new List<object?> { "active" }), ctx));
        Assert.True(ConditionEvaluator.IsTrue(Cmp("tags", "in", new List<object?> { "b", "z" }), ctx));  // any element
        Assert.True(ConditionEvaluator.IsTrue(Cmp("tags", "contains", "a"), ctx));
        Assert.True(ConditionEvaluator.IsTrue(Cmp("n", "between", new List<object?> { 1, 5 }), ctx));  // inclusive
        Assert.False(ConditionEvaluator.IsTrue(Cmp("n", "between", new List<object?> { 6, 9 }), ctx));
    }

    [Fact]
    public void Groups_have_documented_identities()
    {
        var ctx = C();
        Assert.True(ConditionEvaluator.IsTrue(new RuleCondition { Op = "and", Conditions = [] }, ctx));
        Assert.False(ConditionEvaluator.IsTrue(new RuleCondition { Op = "or", Conditions = [] }, ctx));
        Assert.True(ConditionEvaluator.IsTrue(new RuleCondition { Op = "always" }, ctx));
        Assert.True(ConditionEvaluator.IsTrue(null, ctx));
        // not = negation of the AND of its children
        var not = new RuleCondition { Op = "not", Conditions = [Cmp("a", "eq", 1), Cmp("b", "eq", 2)] };
        Assert.True(ConditionEvaluator.IsTrue(not, C(("a", 1.0), ("b", 3.0))));
        Assert.False(ConditionEvaluator.IsTrue(not, C(("a", 1.0), ("b", 2.0))));
    }

    [Fact]
    public void RightRef_reads_the_other_path_and_trace_shows_values()
    {
        var c = new RuleCondition { Op = "compare", Left = "record.owner", Operator = "eq", RightRef = "user.accountId" };
        var t = ConditionEvaluator.Evaluate(c, C(("record.owner", "A1"), ("user.accountId", "A1")));
        Assert.True(t.Result);
        Assert.Equal("A1", t.Actual);
        Assert.Equal("A1", t.Expected);
        Assert.Contains("user.accountId", t.Text);
    }

    [Theory]
    [InlineData("form.activity.riskLevel == 'high' || form.premisesChanged == true", true)]
    [InlineData("form.renewalPeriodYears * 1500", 4500d)]
    [InlineData("sum(fees) + 10", 1260d)]
    [InlineData("max(1, 7, 3) - min([4, 2])", 5d)]
    [InlineData("count(fees)", 2d)]
    [InlineData("len('abc') + len(fees)", 5d)]
    [InlineData("coalesce(missing, '', 'x')", "x")]
    [InlineData("round(10 / 3, 2)", 3.33)]
    [InlineData("lower('ABC') == 'abc' and not false", true)]
    [InlineData("if(form.renewalPeriodYears >= 3, 'long', 'short')", "long")]
    [InlineData("10 % 4", 2d)]
    [InlineData("-form.renewalPeriodYears", -3d)]
    [InlineData("missing + 1", null!)]
    public void Expressions(string expression, object? expected)
    {
        var ctx = C(("form.activity.riskLevel", "high"), ("form.premisesChanged", false), ("form.renewalPeriodYears", 3.0),
            ("fees", new List<object?> { 1000.0, 250.0 }));
        Assert.Equal(expected, RuleExpression.Evaluate(expression, ctx));
    }

    [Fact]
    public void Dates_and_durations()
    {
        var ctx = C(("form.tenancyContract.expiryDate", "2027-08-01"));
        Assert.Equal(new DateTime(2027, 6, 7), RuleExpression.Evaluate("today() + P6M", ctx));
        Assert.Equal(true, RuleExpression.Evaluate("form.tenancyContract.expiryDate >= today() + P6M", ctx));
        Assert.Equal(new DateTime(2029, 12, 7), RuleExpression.Evaluate("addYears(today(), 3)", ctx));
        Assert.Equal(new DateTime(2026, 12, 4), RuleExpression.Evaluate("today() - P3D", ctx));
    }

    [Fact]
    public void Bad_expressions_fail_with_a_message_and_conditions_go_false()
    {
        Assert.Throws<RuleException>(() => RuleExpression.Evaluate("1 +", C()));
        Assert.Throws<RuleException>(() => RuleExpression.Evaluate("nope(1)", C()));
        var t = ConditionEvaluator.Evaluate(new RuleCondition { Op = "expr", Expression = "a ==" }, C());
        Assert.False(t.Result);
        Assert.NotNull(t.Error);
        var bad = ConditionEvaluator.Evaluate(Cmp("a", "between2", 1), C());
        Assert.False(bad.Result);
        Assert.Contains("between2", bad.Error);
    }

    [Fact]
    public void Referenced_paths_skip_functions_keywords_and_durations()
    {
        var paths = RuleExpression.ReferencedPaths("sum(fees.amount) > 3000 && today() + P6M < form.x.date || var.y == true");
        Assert.Equal(["fees.amount", "form.x.date", "var.y"], paths);
    }

    [Theory]
    [InlineData("P3D", 0, 0, 0, 3, 0)]
    [InlineData("PT4H30M", 0, 0, 0, 0, 270)]
    [InlineData("P1Y2M1W", 1, 2, 1, 0, 0)]
    public void Iso_durations(string text, int y, int m, int w, int d, int minutes)
    {
        var x = IsoDuration.Parse(text);
        Assert.Equal((y, m, w, d, minutes), (x.Years, x.Months, x.Weeks, x.Days, (int)x.Time.TotalMinutes));
        Assert.False(IsoDuration.TryParse("P", out _));
        Assert.False(IsoDuration.TryParse("3 days", out _));
    }

    // UAE government calendar from the sample: Mon–Fri 07:30–15:30, 2–3 Dec 2026 holidays.
    private static readonly WorkingCalendar Uae = new(
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday],
        new TimeSpan(7, 30, 0), new TimeSpan(15, 30, 0), [new DateTime(2026, 12, 2), new DateTime(2026, 12, 3)]);

    [Fact]
    public void Working_days_skip_weekends_and_holidays()
    {
        // Tue 1 Dec 10:00 + 3 working days: 2–3 Dec holidays, Fri 4 (1), Mon 7 (2), Tue 8 (3).
        Assert.Equal(new DateTime(2026, 12, 8, 10, 0, 0), Uae.Add(new DateTime(2026, 12, 1, 10, 0, 0), IsoDuration.Parse("P3D")));
        // Saturday start rolls to Monday 07:30.
        Assert.Equal(new DateTime(2026, 12, 7, 7, 30, 0), Uae.NextWorkingMoment(new DateTime(2026, 12, 5, 12, 0, 0)));
        // 4 working hours from Fri 14:00: 1.5h on Friday, 2.5h on Monday.
        Assert.Equal(new DateTime(2026, 12, 7, 10, 0, 0), Uae.Add(new DateTime(2026, 12, 4, 14, 0, 0), IsoDuration.Parse("PT4H")));
        // After hours: counted from the next morning.
        Assert.Equal(new DateTime(2026, 12, 9, 7, 30, 0), Uae.Add(new DateTime(2026, 12, 7, 18, 0, 0), IsoDuration.Parse("P1D")));
    }

    [Fact]
    public void Working_time_between()
    {
        Assert.Equal(TimeSpan.FromHours(8), Uae.WorkingTimeBetween(new DateTime(2026, 12, 4, 0, 0, 0), new DateTime(2026, 12, 7, 0, 0, 0)));
        Assert.Equal(TimeSpan.FromHours(3.5), Uae.WorkingTimeBetween(new DateTime(2026, 12, 4, 12, 0, 0), new DateTime(2026, 12, 7, 0, 0, 0)));
        Assert.Equal(TimeSpan.Zero, Uae.WorkingTimeBetween(new DateTime(2026, 12, 2, 8, 0, 0), new DateTime(2026, 12, 3, 15, 0, 0)));
        var always = WorkingCalendar.AlwaysOn();
        Assert.Equal(new DateTime(2026, 12, 15, 9, 0, 0), always.Add(new DateTime(2026, 12, 1, 9, 0, 0), IsoDuration.Parse("P14D")));
    }

    [Fact]
    public void Mapping_from_generated_conditions_accepts_ref_objects()
    {
        var def = Vsd.Domain.Definition.DefinitionJson.Parse(TestPaths.TradeLicenseRenewal);
        var t6 = def.Journey.Transitions.Single(t => t.Id == "t6");
        var rule = RuleMapping.ToRule(t6.Condition)!;
        Assert.Equal("or", rule.Op);
        Assert.Equal("and", rule.Conditions![1].Op);
        Assert.Equal("ge", rule.Conditions[1].Conditions![1].Operator);
        Assert.Equal(3d, rule.Conditions[1].Conditions![1].Right);

        var json = JsonNode.Parse("""{ "op": "compare", "left": "a", "operator": "eq", "right": { "ref": "b" } }""")!.ToJsonString();
        var c = System.Text.Json.JsonSerializer.Deserialize<Vsd.Domain.Definition.Condition>(json, new System.Text.Json.JsonSerializerOptions
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase) },
        })!;
        var mapped = RuleMapping.ToRule(c)!;
        Assert.Equal("b", mapped.RightRef);
        Assert.True(ConditionEvaluator.IsTrue(mapped, C(("a", 1.0), ("b", 1.0))));
    }
}
