using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Rules;
using Vsd.Runtime.Engine.State;

namespace Vsd.Runtime.Engine.Engine
{
    /// <summary>
    /// Resolves rule paths against a case:
    /// form.* / case.* / any other data root → <see cref="CaseState.Data"/>;
    /// var.&lt;id&gt; → explicitly set value, else bound path, else computed expression, else defaultValue;
    /// step.&lt;id&gt;.outcome|assignee|completedBy|visits|comment; user.id|roles; fees → applicable fee rows;
    /// case.status / case.id / case.version / case.submitter are built in.
    /// Paths that cross a list project the remainder over its items (fees.amount → [1500, 10]).
    /// </summary>
    public sealed class CaseRuleContext : IRuleContext
    {
        private readonly CaseState _state;
        private readonly ServiceModel _model;
        private readonly string _userId;
        private readonly HashSet<string> _evaluating = new HashSet<string>(StringComparer.Ordinal);

        public CaseRuleContext(CaseState state, ServiceModel model, string userId, DateTime nowUtc)
        {
            _state = state;
            _model = model;
            _userId = userId;
            NowUtc = nowUtc;
        }

        public DateTime NowUtc { get; }

        /// <summary>now() and today() in the shared rules core: the runtime works in UTC.</summary>
        public DateTime Now => NowUtc;

        public object Resolve(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var parts = path.Split('.');
            switch (parts[0])
            {
                case "var":
                    return parts.Length < 2 ? null : Walk(Variable(parts[1]), parts, 2);
                case "step":
                    return parts.Length < 3 ? null : StepValue(parts[1], parts[2]);
                case "user":
                    return parts.Length < 2 ? _userId : UserValue(parts[1]);
                case "fees":
                    return Walk(Fees(), parts, 1);
                case "case":
                    if (parts.Length == 2)
                    {
                        switch (parts[1])
                        {
                            case "status": return _state.Status;
                            case "id": return _state.CaseId;
                            case "version": return _state.Version;
                            case "submitter": return _state.SubmitterUserId;
                            case "result": return _state.Result;
                        }
                    }
                    break;
            }
            return _state.Data.TryGetValue(parts[0], out var root) ? Walk(root, parts, 1) : null;
        }

        private static object Walk(object current, string[] parts, int index)
        {
            for (var i = index; i < parts.Length; i++)
            {
                if (current == null) return null;
                if (current is IDictionary<string, object> map)
                {
                    current = map.TryGetValue(parts[i], out var next) ? next : null;
                    continue;
                }
                if (current is IList list && !(current is string))
                {
                    var rest = parts.Skip(i).ToArray();
                    return list.Cast<object>().Select(item => Walk(item, rest, 0)).ToList();
                }
                return null;
            }
            return current;
        }

        private object Variable(string id)
        {
            if (_state.Vars.TryGetValue(id, out var set)) return set;
            var v = _model.Variables.FirstOrDefault(x => x.Id == id);
            if (v == null) return null;
            if (!_evaluating.Add(id)) throw new WorkflowException("Variable '" + id + "' refers to itself.");
            try
            {
                if (!string.IsNullOrEmpty(v.BindingPath))
                {
                    var bound = Resolve(v.BindingPath);
                    if (bound != null) return bound;
                }
                if (!string.IsNullOrEmpty(v.Expression)) return RuleExpression.Evaluate(v.Expression, this) ?? v.DefaultValue;
                return v.DefaultValue;
            }
            finally
            {
                _evaluating.Remove(id);
            }
        }

        private object StepValue(string stepId, string field)
        {
            if (!_state.Steps.TryGetValue(stepId, out var rec)) return null;
            switch (field)
            {
                case "outcome": return rec.Outcome;
                case "assignee": return rec.Assignee;
                case "completedBy": return rec.CompletedBy;
                case "visits": return (double)rec.Visits;
                case "comment": return rec.Comment;
                case "completedOn": return rec.CompletedOn;
                default: return null;
            }
        }

        private object UserValue(string field)
        {
            if (field == "id") return _userId;
            _model.Users.TryGetValue(_userId ?? "", out var user);
            switch (field)
            {
                case "roles": return user == null ? new List<object>() : user.RoleIds.Cast<object>().ToList();
                case "manager": return user?.ManagerUserId;
                case "name": return user?.Name;
                default: return null;
            }
        }

        private List<object> Fees()
        {
            var rows = new List<object>();
            foreach (var fee in _model.Fees)
            {
                if (!ConditionEvaluator.Evaluate(fee.When, this)) continue;
                var amount = fee.Amount.HasValue ? fee.Amount.Value : (RuleValues.TryNumber(RuleExpression.Evaluate(fee.AmountExpression, this), out var a) ? a : 0);
                rows.Add(new Dictionary<string, object>(StringComparer.Ordinal) { ["id"] = fee.Id, ["amount"] = amount });
            }
            return rows;
        }
    }

    /// <summary>Writes values to rule paths (updateField targets, response mappings).</summary>
    public static class CaseData
    {
        public static void Set(CaseState state, string path, object value)
        {
            var parts = path.Split('.');
            if (parts.Length < 2) throw new WorkflowException("Cannot write to path '" + path + "'.");
            switch (parts[0])
            {
                case "var":
                    state.Vars[parts[1]] = value;
                    return;
                case "step":
                    if (parts.Length == 3 && parts[2] == "outcome") { state.StepRecord(parts[1]).Outcome = RuleValues.ToText(value); return; }
                    throw new WorkflowException("Only step.<id>.outcome is writable.");
                case "user":
                case "fees":
                    throw new WorkflowException("Path '" + path + "' is read-only.");
            }
            var node = state.Root(parts[0]);
            for (var i = 1; i < parts.Length - 1; i++)
            {
                if (!(node.TryGetValue(parts[i], out var next) && next is Dictionary<string, object> child))
                {
                    child = new Dictionary<string, object>(StringComparer.Ordinal);
                    node[parts[i]] = child;
                }
                node = child;
            }
            node[parts[parts.Length - 1]] = value is DateTime dt ? (object)dt.ToString("o", System.Globalization.CultureInfo.InvariantCulture) : value;
            state.DirtyPaths.Add(path);
        }
    }
}
