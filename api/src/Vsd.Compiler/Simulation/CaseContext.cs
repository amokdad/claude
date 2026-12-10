using System.Text.Json.Nodes;
using Vsd.Compiler.Simulation.Rules;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Simulation;

/// <summary>
/// Rule context for one simulated case. Paths:
/// <c>form.*</c>, <c>applicant.*</c>, <c>user.*</c> and any other root come from the sample data;
/// <c>var.&lt;id&gt;</c> is computed (data override, expression, binding path, default);
/// <c>case.status</c>; <c>step.&lt;id&gt;.outcome|selectedOutcome|assignee|visits</c>;
/// <c>fees.amount</c> (list of applicable amounts), <c>fees.total</c>, <c>fees.&lt;feeId&gt;</c>.
/// </summary>
internal sealed class CaseContext(ServiceDefinition definition, JsonObject data) : IRuleContext
{
    private readonly HashSet<string> _evaluating = [];
    private readonly HashSet<string> _warned = [];

    public DateTime Now { get; set; }
    public string? Status { get; set; }
    public string CaseId { get; set; } = "SIM-000001";
    public Dictionary<string, string> StepOutcome { get; } = [];
    public Dictionary<string, string> StepAssignee { get; } = [];
    public Dictionary<string, int> Visits { get; } = [];
    public List<SimMessage> Warnings { get; } = [];

    public object? Resolve(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (path == "now") return Now;
        if (path == "today") return Now.Date;

        if (path.StartsWith("var.", StringComparison.Ordinal)) return Variable(path[4..]);

        if (path.StartsWith("case.", StringComparison.Ordinal))
        {
            var key = path[5..];
            if (key == "status") return Status;
            if (key == "id") return CaseId;
            return Lookup(path);
        }

        if (path.StartsWith("step.", StringComparison.Ordinal))
        {
            var parts = path.Split('.');
            if (parts.Length >= 3)
            {
                var stepId = parts[1];
                switch (parts[2])
                {
                    case "outcome":
                    case "selectedOutcome":
                        return StepOutcome.GetValueOrDefault(stepId) ?? Lookup(path);
                    case "assignee":
                        return StepAssignee.GetValueOrDefault(stepId) ?? Lookup(path);
                    case "visits":
                        return (double)Visits.GetValueOrDefault(stepId);
                }
            }
            return Lookup(path);
        }

        if (path == "fees" || path.StartsWith("fees.", StringComparison.Ordinal))
        {
            var key = path.Length > 5 ? path[5..] : "amount";
            var fees = ComputeFees();
            if (key == "amount") return fees.Where(f => f.Applies).Select(f => (object?)f.Amount).ToList();
            if (key == "total") return fees.Where(f => f.Applies).Sum(f => f.Amount + f.Vat);
            var fee = fees.FirstOrDefault(f => f.FeeId == key);
            return fee is null ? Lookup(path) : fee.Applies ? fee.Amount : 0d;
        }

        return Lookup(path);
    }

    /// <summary>Variable value: data override (var.x), expression, binding path, default value.</summary>
    public object? Variable(string id)
    {
        var overridden = Lookup("var." + id, out var found);
        if (found) return overridden;
        var v = definition.Variables?.FirstOrDefault(x => x.Id == id);
        if (v is null) return null;
        if (!_evaluating.Add("var." + id))
        {
            Warn(SimMessages.Create("rule.error", ("where", "var." + id), ("error", "circular reference")));
            return null;
        }
        try
        {
            if (!string.IsNullOrWhiteSpace(v.Expression))
            {
                try { return RuleValues.Normalize(RuleExpression.Evaluate(v.Expression, this)); }
                catch (RuleException ex)
                {
                    Warn(SimMessages.Create("rule.error", ("where", "var." + id), ("error", ex.Message)));
                    return null;
                }
            }
            if (v.Binding?.Path is { Length: > 0 } bp)
            {
                var bound = Lookup(bp, out var bf);
                if (bf) return bound;
            }
            return RuleMapping.FromJson(v.DefaultValue);
        }
        finally
        {
            _evaluating.Remove("var." + id);
        }
    }

    public Dictionary<string, object?> AllVariables() =>
        (definition.Variables ?? []).ToDictionary(v => v.Id, v => Variable(v.Id));

    /// <summary>Fees with their applicability (when) and amount (fixed or expression).</summary>
    public List<FeeLine> ComputeFees()
    {
        var lines = new List<FeeLine>();
        if (!_evaluating.Add("fees")) return lines; // a fee expression referring to fees
        try
        {
            foreach (var f in definition.Fees ?? [])
            {
                var line = new FeeLine { FeeId = f.Id, Name = f.Name, Currency = f.Currency };
                if (f.When is not null)
                {
                    line.When = ConditionEvaluator.Evaluate(RuleMapping.ToRule(f.When), this);
                    line.Applies = line.When.Result;
                }
                else line.Applies = true;

                if (f.Amount is { } fixedAmount) line.Amount = fixedAmount;
                else if (!string.IsNullOrWhiteSpace(f.AmountExpression))
                {
                    try
                    {
                        var v = RuleExpression.Evaluate(f.AmountExpression, this);
                        line.Amount = RuleValues.TryNumber(RuleValues.Normalize(v), out var d) ? d : 0;
                    }
                    catch (RuleException ex)
                    {
                        line.Error = ex.Message;
                    }
                }
                line.Vat = Math.Round(line.Amount * (f.VatPercent ?? 0) / 100, 2);
                lines.Add(line);
            }
        }
        finally
        {
            _evaluating.Remove("fees");
        }
        return lines;
    }

    public void Warn(SimMessage m)
    {
        if (_warned.Add(m.Text)) Warnings.Add(m);
    }

    public object? Lookup(string path) => Lookup(path, out _);

    /// <summary>Finds a dotted path in the sample data; accepts nested objects and flat dotted keys at any level.</summary>
    public object? Lookup(string path, out bool found)
    {
        var segments = path.Split('.');
        var node = Walk(data, segments, 0, out found);
        return found ? RuleMapping.FromNode(node) : null;
    }

    private static JsonNode? Walk(JsonNode? node, string[] segs, int i, out bool found)
    {
        found = false;
        if (i == segs.Length) { found = true; return node; }
        if (node is not JsonObject obj) return null;
        // Longest key first so { "form.activity": {...} } and { "form": { "activity": ... } } both work.
        for (var j = segs.Length; j > i; j--)
        {
            var key = string.Join('.', segs, i, j - i);
            if (obj.TryGetPropertyValue(key, out var child))
            {
                var r = Walk(child, segs, j, out found);
                if (found) return r;
            }
        }
        return null;
    }
}
