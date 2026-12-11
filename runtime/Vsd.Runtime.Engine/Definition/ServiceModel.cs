using System;
using System.Collections.Generic;
using System.Linq;
using Vsd.Runtime.Engine.Json;

namespace Vsd.Runtime.Engine.Definition
{
    /// <summary>
    /// Read-only view of a published service definition (the schema contract), reduced to what the
    /// runtime executes. Built from the same definition.json the compiler emits as a config row.
    /// Conditions stay as raw JSON nodes and are evaluated by <see cref="Rules.ConditionEvaluator"/>.
    /// </summary>
    public sealed class ServiceModel
    {
        public string ServiceId;
        public string Version;
        /// <summary>Publisher prefix (data.publisherPrefix, default vsd); names the case columns the compiler adds.</summary>
        public string Prefix = "vsd";
        /// <summary>Status ids in statusModel order (the compiler derives choice values from this order).</summary>
        public List<string> StatusIds = new List<string>();
        public string Status;
        public string InFlightPolicy;
        public Dictionary<string, string> StepMapping = new Dictionary<string, string>(StringComparer.Ordinal);
        public string StartStepId;
        public List<StepModel> Steps = new List<StepModel>();
        public List<TransitionModel> Transitions = new List<TransitionModel>();
        public Dictionary<string, string> StatusCategories = new Dictionary<string, string>(StringComparer.Ordinal);
        public List<VariableModel> Variables = new List<VariableModel>();
        public Dictionary<string, AssignmentStrategyModel> AssignmentStrategies = new Dictionary<string, AssignmentStrategyModel>(StringComparer.Ordinal);
        public Dictionary<string, ApprovalPolicyModel> ApprovalPolicies = new Dictionary<string, ApprovalPolicyModel>(StringComparer.Ordinal);
        public Dictionary<string, CalendarModel> Calendars = new Dictionary<string, CalendarModel>(StringComparer.Ordinal);
        public Dictionary<string, SlaPolicyModel> SlaPolicies = new Dictionary<string, SlaPolicyModel>(StringComparer.Ordinal);
        public string ServiceSlaPolicyId;
        public Dictionary<string, ActionModel> Actions = new Dictionary<string, ActionModel>(StringComparer.Ordinal);
        public Dictionary<string, UserModel> Users = new Dictionary<string, UserModel>(StringComparer.Ordinal);
        public Dictionary<string, TeamModel> Teams = new Dictionary<string, TeamModel>(StringComparer.Ordinal);
        public List<FeeModel> Fees = new List<FeeModel>();
        /// <summary>Service display name ({ en, ar }), used in notification subjects.</summary>
        public Dictionary<string, object> Name;
        /// <summary>Applicant contact fields found on the forms (type email / phone): field id + bound column.</summary>
        public List<ContactFieldModel> ContactFields = new List<ContactFieldModel>();
        /// <summary>Form field id → bound column, so form.&lt;id&gt; placeholders can fall back to case.&lt;column&gt;.</summary>
        public Dictionary<string, string> FieldColumns = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Request-number column of the case table (same rule as the compiler's ServiceIndex.CaseNumberColumn).</summary>
        public string CaseNumberColumn;

        private Dictionary<string, StepModel> _stepIndex;

        public StepModel Step(string id)
        {
            if (_stepIndex == null) _stepIndex = Steps.ToDictionary(s => s.Id, StringComparer.Ordinal);
            if (id != null && _stepIndex.TryGetValue(id, out var step)) return step;
            throw new WorkflowException("Step '" + id + "' is not defined in " + ServiceId + " v" + Version + ".");
        }

        public bool HasStep(string id)
        {
            return id != null && Steps.Any(s => s.Id == id);
        }

        public IEnumerable<TransitionModel> TransitionsFrom(string stepId) => Transitions.Where(t => t.From == stepId);

        public IEnumerable<TransitionModel> TransitionsTo(string stepId) => Transitions.Where(t => t.To == stepId);

        public static ServiceModel Parse(string definitionJson) => FromJson(JsonValue.Parse(definitionJson));

        public static ServiceModel FromJson(object root)
        {
            var m = new ServiceModel();
            var meta = J.Obj(root, "metadata");
            var ver = J.Obj(root, "versioning");
            var journey = J.Obj(root, "journey") ?? throw new WorkflowException("Definition has no journey.");
            m.ServiceId = J.Str(meta, "id");
            m.Name = J.Obj(meta, "name");
            m.Version = J.Str(ver, "version");
            m.Status = J.Str(ver, "status");
            m.InFlightPolicy = J.Str(ver, "inFlightPolicy") ?? "finishOnOriginal";
            foreach (var map in J.Objs(ver, "stepMapping")) m.StepMapping[J.Str(map, "fromStepId")] = J.Str(map, "toStepId");

            m.StartStepId = J.Str(journey, "startStepId");
            foreach (var s in J.Objs(journey, "statusModel"))
            {
                m.StatusCategories[J.Str(s, "id")] = J.Str(s, "category");
                m.StatusIds.Add(J.Str(s, "id"));
            }
            var prefix = J.Str(J.Obj(root, "data"), "publisherPrefix");
            if (!string.IsNullOrWhiteSpace(prefix)) m.Prefix = prefix.Trim().ToLowerInvariant();
            var caseTable = J.Objs(J.Obj(root, "data"), "tables").FirstOrDefault(t => J.Bool(t, "isCaseTable"));
            m.CaseNumberColumn = J.Str(caseTable, "primaryColumn")
                                 ?? J.Objs(caseTable, "columns").Where(c => J.Str(c, "type") == "autoNumber").Select(c => J.Str(c, "logicalName")).FirstOrDefault()
                                 ?? m.Prefix + "_requestid";
            var order = 0;
            foreach (var s in J.Objs(journey, "steps")) m.Steps.Add(StepModel.FromJson(s));
            foreach (var t in J.Objs(journey, "transitions"))
            {
                m.Transitions.Add(new TransitionModel
                {
                    Id = J.Str(t, "id"),
                    From = J.Str(t, "from"),
                    To = J.Str(t, "to"),
                    OutcomeId = J.Str(t, "outcomeId"),
                    Condition = J.Obj(t, "condition"),
                    Priority = J.Int(t, "priority"),
                    IsDefault = J.Bool(t, "isDefault"),
                    IsLoopBack = J.Bool(t, "isLoopBack"),
                    Order = order++,
                });
            }

            foreach (var v in J.Objs(root, "variables"))
            {
                var binding = J.Obj(v, "binding");
                m.Variables.Add(new VariableModel
                {
                    Id = J.Str(v, "id"),
                    Type = J.Str(v, "type"),
                    DefaultValue = J.Get(v, "defaultValue"),
                    Expression = J.Str(v, "expression"),
                    BindingPath = J.Str(binding, "path"),
                    BindingColumn = J.Str(binding, "column"),
                });
            }

            foreach (var a in J.Objs(root, "assignmentStrategies"))
            {
                var s = new AssignmentStrategyModel
                {
                    Id = J.Str(a, "id"),
                    Type = J.Str(a, "type"),
                    UserId = J.Str(a, "userId"),
                    TeamId = J.Str(a, "teamId"),
                    RoleId = J.Str(a, "roleId"),
                    Queue = J.Str(a, "queue"),
                    ClaimMode = J.Str(a, "claimMode") ?? "direct",
                    PreviousStepId = J.Str(a, "previousStepId"),
                    Field = J.Str(a, "field"),
                    Expression = J.Str(a, "expression"),
                    UseOutOfOfficeDelegates = J.Bool(a, "useOutOfOfficeDelegates", true),
                    FallbackStrategyId = J.Str(a, "fallbackStrategyId"),
                };
                foreach (var row in J.Objs(a, "valueMap"))
                    s.ValueMap.Add(new ValueMapRow { Value = J.Get(row, "value"), IsDefault = J.Bool(row, "isDefault"), StrategyId = J.Str(row, "strategyId") });
                m.AssignmentStrategies[s.Id] = s;
            }

            foreach (var a in J.Objs(root, "approvalPolicies"))
            {
                var p = new ApprovalPolicyModel
                {
                    Id = J.Str(a, "id"),
                    Mode = J.Str(a, "mode") ?? "single",
                    ApproveOutcomeId = J.Str(a, "approveOutcomeId") ?? "approved",
                    RejectOutcomeId = J.Str(a, "rejectOutcomeId") ?? "rejected",
                    ReturnOutcomeId = J.Str(a, "returnOutcomeId"),
                    RequireCommentOnReject = J.Bool(a, "requireCommentOnReject", true),
                };
                foreach (var l in J.Objs(a, "levels"))
                    p.Levels.Add(new ApprovalLevelModel { Id = J.Str(l, "id"), AssignmentStrategyId = J.Str(l, "assignmentStrategyId"), When = J.Obj(l, "when"), SlaPolicyId = J.Str(l, "slaPolicyId") });
                var c = J.Obj(a, "committee");
                if (c != null)
                {
                    p.Committee = new CommitteeModel
                    {
                        TeamId = J.Str(c, "teamId"),
                        MemberUserIds = J.Strs(c, "memberUserIds"),
                        QuorumType = J.Str(c, "quorumType") ?? "majority",
                        QuorumValue = J.Num(c, "quorumValue"),
                        RejectRule = J.Str(c, "rejectRule") ?? "anyReject",
                        ChairUserId = J.Str(c, "chairUserId"),
                    };
                }
                m.ApprovalPolicies[p.Id] = p;
            }

            var sla = J.Obj(root, "sla");
            m.ServiceSlaPolicyId = J.Str(sla, "serviceSlaPolicyId");
            foreach (var c in J.Objs(sla, "calendars"))
            {
                var hours = J.Obj(c, "workingHours");
                var cal = new CalendarModel
                {
                    Id = J.Str(c, "id"),
                    TimeZone = J.Str(c, "timeZone") ?? "UTC",
                    WorkingDays = J.Strs(c, "workingDays"),
                    Start = ParseClock(J.Str(hours, "start"), TimeSpan.Zero),
                    End = ParseClock(J.Str(hours, "end"), TimeSpan.FromHours(24)),
                };
                foreach (var h in J.Objs(c, "holidays"))
                    if (DateTime.TryParse(J.Str(h, "date"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d))
                        cal.Holidays.Add(d.Date);
                m.Calendars[cal.Id] = cal;
            }
            foreach (var p in J.Objs(sla, "policies"))
            {
                var pol = new SlaPolicyModel
                {
                    Id = J.Str(p, "id"),
                    Target = J.Str(p, "target"),
                    CalendarId = J.Str(p, "calendarId"),
                    PauseWhen = J.Obj(p, "pauseWhen"),
                    PauseOnStatuses = J.Strs(p, "pauseOnStatuses"),
                    OnBreach = ActionInvocation.ListFrom(p, "onBreach"),
                };
                foreach (var w in J.Objs(p, "warnings"))
                    pol.Warnings.Add(new SlaWarningModel { AtPercent = J.Int(w, "atPercent") ?? 100, Actions = ActionInvocation.ListFrom(w, "actions") });
                m.SlaPolicies[pol.Id] = pol;
            }

            foreach (var a in J.Objs(root, "actions"))
            {
                var retry = J.Obj(a, "retry");
                var act = new ActionModel
                {
                    Id = J.Str(a, "id"),
                    Type = J.Str(a, "type"),
                    Raw = a,
                    Async = J.Bool(a, "async"),
                    MaxAttempts = Math.Max(1, J.Int(retry, "maxAttempts") ?? 1),
                    Backoff = J.Str(retry, "backoff"),
                };
                m.Actions[act.Id] = act;
            }

            var org = J.Obj(root, "org");
            foreach (var u in J.Objs(org, "users"))
            {
                var ooo = J.Obj(u, "outOfOffice");
                m.Users[J.Str(u, "id")] = new UserModel
                {
                    Id = J.Str(u, "id"),
                    Name = J.Str(u, "name"),
                    ManagerUserId = J.Str(u, "managerUserId"),
                    RoleIds = J.Strs(u, "roleIds"),
                    DataverseId = J.Str(u, "dataverseId"),
                    Email = J.Str(u, "email"),
                    OutOfOfficeFrom = ParseDate(J.Str(ooo, "from")),
                    OutOfOfficeUntil = ParseDate(J.Str(ooo, "until")),
                    DelegateUserId = J.Str(ooo, "delegateUserId"),
                };
            }
            foreach (var t in J.Objs(org, "teams"))
            {
                m.Teams[J.Str(t, "id")] = new TeamModel
                {
                    Id = J.Str(t, "id"),
                    Name = J.Str(t, "name"),
                    MemberUserIds = J.Strs(t, "memberUserIds"),
                    RoleIds = J.Strs(t, "roleIds"),
                    HasQueue = J.Bool(t, "hasQueue"),
                    DataverseId = J.Str(t, "dataverseId"),
                };
            }

            foreach (var form in J.Objs(root, "forms"))
                foreach (var section in J.Objs(form, "sections"))
                    foreach (var field in J.Objs(section, "fields"))
                    {
                        var fieldId = J.Str(field, "id");
                        var column = J.Str(J.Obj(field, "binding"), "column");
                        if (fieldId != null && column != null && !m.FieldColumns.ContainsKey(fieldId)) m.FieldColumns[fieldId] = column;
                        var type = J.Str(field, "type");
                        if (type != "email" && type != "phone") continue;
                        var id = J.Str(field, "id");
                        if (id == null || m.ContactFields.Any(c => c.FieldId == id)) continue;
                        var binding = J.Obj(field, "binding");
                        m.ContactFields.Add(new ContactFieldModel { FieldId = id, Kind = type, Column = J.Str(binding, "column"), Path = J.Str(binding, "path") });
                    }

            foreach (var f in J.Objs(root, "fees"))
            {
                m.Fees.Add(new FeeModel { Id = J.Str(f, "id"), Amount = J.Num(f, "amount"), AmountExpression = J.Str(f, "amountExpression"), When = J.Obj(f, "when") });
            }

            if (string.IsNullOrEmpty(m.StartStepId) || !m.HasStep(m.StartStepId))
                throw new WorkflowException("Definition start step '" + m.StartStepId + "' does not exist.");
            return m;
        }

        private static TimeSpan ParseClock(string text, TimeSpan fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            var parts = text.Split(':');
            return new TimeSpan(int.Parse(parts[0]), int.Parse(parts[1]), 0);
        }

        private static DateTime? ParseDate(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            return DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d.Date : (DateTime?)null;
        }
    }

    public sealed class StepModel
    {
        public string Id;
        public string Type;
        public string Channel;
        public string Status;
        public string AssignmentStrategyId;
        public string ApprovalPolicyId;
        public string SlaPolicyId;
        public List<string> OutcomeIds = new List<string>();
        /// <summary>Step name { en, ar } (ar may be null).</summary>
        public string NameEn;
        public string NameAr;
        /// <summary>Outcome id -> [en, ar] label, for the back-office inbox and the portal.</summary>
        public Dictionary<string, string[]> OutcomeLabels = new Dictionary<string, string[]>(StringComparer.Ordinal);
        public HashSet<string> SlaPausingOutcomes = new HashSet<string>(StringComparer.Ordinal);
        public List<ActionInvocation> OnEnter = new List<ActionInvocation>();
        public List<ActionInvocation> OnExit = new List<ActionInvocation>();
        public List<BoundaryTimerModel> Timers = new List<BoundaryTimerModel>();
        public string DecisionMode = "firstMatch";
        public JoinModel Join;
        public List<string> AutomatedActionIds = new List<string>();
        public string AutomatedFallbackStepId;
        public string TimerDuration;
        public string TimerUntil;
        public string TimerCalendarId;
        public int? LoopMaxIterations;
        public string LoopOnExceededStepId;
        public string EndResult;
        public string PaymentSuccessOutcomeId;
        public string PaymentFailureOutcomeId;
        public string PaymentWindow;

        public static StepModel FromJson(Dictionary<string, object> s)
        {
            var step = new StepModel
            {
                Id = J.Str(s, "id"),
                Type = J.Str(s, "type"),
                Channel = J.Str(s, "channel"),
                Status = J.Str(s, "status"),
                AssignmentStrategyId = J.Str(s, "assignmentStrategyId"),
                ApprovalPolicyId = J.Str(s, "approvalPolicyId"),
                SlaPolicyId = J.Str(s, "slaPolicyId"),
                OnEnter = ActionInvocation.ListFrom(s, "onEnter"),
                OnExit = ActionInvocation.ListFrom(s, "onExit"),
            };
            var name = J.Obj(s, "name");
            step.NameEn = J.Str(name, "en") ?? step.Id;
            step.NameAr = J.Str(name, "ar");
            foreach (var o in J.Objs(s, "outcomes"))
            {
                step.OutcomeIds.Add(J.Str(o, "id"));
                var label = J.Obj(o, "label");
                step.OutcomeLabels[J.Str(o, "id")] = new[] { J.Str(label, "en") ?? J.Str(o, "id"), J.Str(label, "ar") };
                if (J.Bool(o, "pausesSla")) step.SlaPausingOutcomes.Add(J.Str(o, "id"));
            }
            foreach (var t in J.Objs(s, "timers"))
            {
                step.Timers.Add(new BoundaryTimerModel
                {
                    Id = J.Str(t, "id"),
                    After = J.Str(t, "after"),
                    CalendarId = J.Str(t, "calendarId"),
                    Interrupting = J.Bool(t, "interrupting"),
                    TargetStepId = J.Str(t, "targetStepId"),
                    Actions = ActionInvocation.ListFrom(t, "actions"),
                });
            }
            step.DecisionMode = J.Str(J.Obj(s, "decision"), "mode") ?? "firstMatch";
            var join = J.Obj(s, "join");
            if (join != null)
            {
                step.Join = new JoinModel
                {
                    Mode = J.Str(join, "mode") ?? "all",
                    Quorum = J.Int(join, "quorum"),
                    SplitStepId = J.Str(join, "splitStepId"),
                    CancelRemaining = J.Bool(join, "cancelRemaining"),
                    Timeout = J.Str(join, "timeout"),
                    OnTimeout = J.Str(join, "onTimeout") ?? "continue",
                };
            }
            var auto = J.Obj(s, "automated");
            step.AutomatedActionIds = J.Strs(auto, "actionIds");
            step.AutomatedFallbackStepId = J.Str(auto, "fallbackStepId");
            var timer = J.Obj(s, "timer");
            step.TimerDuration = J.Str(timer, "duration");
            step.TimerUntil = J.Str(timer, "until");
            step.TimerCalendarId = J.Str(timer, "calendarId");
            var loop = J.Obj(s, "loop");
            step.LoopMaxIterations = J.Int(loop, "maxIterations");
            step.LoopOnExceededStepId = J.Str(loop, "onExceededStepId");
            step.EndResult = J.Str(J.Obj(s, "end"), "result") ?? "success";
            var pay = J.Obj(s, "payment");
            step.PaymentSuccessOutcomeId = J.Str(pay, "successOutcomeId");
            step.PaymentFailureOutcomeId = J.Str(pay, "failureOutcomeId");
            step.PaymentWindow = J.Str(pay, "paymentWindow");
            return step;
        }

        /// <summary>Steps that wait for a person (or an external callback) to report an outcome.</summary>
        public bool IsWaiting => Type == StepTypes.Task || Type == StepTypes.Approval || Type == StepTypes.Payment
                                 || Type == StepTypes.SubProcess || Type == StepTypes.Start;
    }

    public static class StepTypes
    {
        public const string Start = "start";
        public const string Task = "task";
        public const string Approval = "approval";
        public const string Decision = "decision";
        public const string ParallelSplit = "parallelSplit";
        public const string ParallelJoin = "parallelJoin";
        public const string SubProcess = "subProcess";
        public const string Payment = "payment";
        public const string Automated = "automated";
        public const string Timer = "timer";
        public const string Notification = "notification";
        public const string End = "end";
    }

    public sealed class TransitionModel
    {
        public string Id;
        public string From;
        public string To;
        public string OutcomeId;
        public Dictionary<string, object> Condition;
        public int? Priority;
        public bool IsDefault;
        public bool IsLoopBack;
        public int Order;
    }

    public sealed class JoinModel
    {
        public string Mode;
        public int? Quorum;
        public string SplitStepId;
        public bool CancelRemaining;
        public string Timeout;
        public string OnTimeout;
    }

    public sealed class BoundaryTimerModel
    {
        public string Id;
        public string After;
        public string CalendarId;
        public bool Interrupting;
        public string TargetStepId;
        public List<ActionInvocation> Actions = new List<ActionInvocation>();
    }

    public sealed class ActionInvocation
    {
        public string ActionId;
        public Dictionary<string, object> When;
        public Dictionary<string, object> Params;

        public static List<ActionInvocation> ListFrom(object node, string key)
        {
            return J.Objs(node, key).Select(a => new ActionInvocation
            {
                ActionId = J.Str(a, "actionId"),
                When = J.Obj(a, "when"),
                Params = J.Obj(a, "params"),
            }).ToList();
        }
    }

    public sealed class VariableModel
    {
        public string Id;
        public string Type;
        public object DefaultValue;
        public string Expression;
        public string BindingPath;
        public string BindingColumn;
    }

    public sealed class AssignmentStrategyModel
    {
        public string Id;
        public string Type;
        public string UserId;
        public string TeamId;
        public string RoleId;
        public string Queue;
        public string ClaimMode;
        public string PreviousStepId;
        public string Field;
        public string Expression;
        public bool UseOutOfOfficeDelegates = true;
        public string FallbackStrategyId;
        public List<ValueMapRow> ValueMap = new List<ValueMapRow>();
    }

    public sealed class ValueMapRow
    {
        public object Value;
        public bool IsDefault;
        public string StrategyId;
    }

    public sealed class ApprovalPolicyModel
    {
        public string Id;
        public string Mode;
        public List<ApprovalLevelModel> Levels = new List<ApprovalLevelModel>();
        public CommitteeModel Committee;
        public string ApproveOutcomeId;
        public string RejectOutcomeId;
        public string ReturnOutcomeId;
        public bool RequireCommentOnReject;
    }

    public sealed class ApprovalLevelModel
    {
        public string Id;
        public string AssignmentStrategyId;
        public Dictionary<string, object> When;
        public string SlaPolicyId;
    }

    public sealed class CommitteeModel
    {
        public string TeamId;
        public List<string> MemberUserIds = new List<string>();
        public string QuorumType;
        public double? QuorumValue;
        public string RejectRule;
        public string ChairUserId;
    }

    public sealed class CalendarModel
    {
        public string Id;
        public string TimeZone;
        public List<string> WorkingDays = new List<string>();
        public TimeSpan Start;
        public TimeSpan End;
        public HashSet<DateTime> Holidays = new HashSet<DateTime>();
    }

    public sealed class SlaPolicyModel
    {
        public string Id;
        public string Target;
        public string CalendarId;
        public List<SlaWarningModel> Warnings = new List<SlaWarningModel>();
        public List<ActionInvocation> OnBreach = new List<ActionInvocation>();
        public Dictionary<string, object> PauseWhen;
        public List<string> PauseOnStatuses = new List<string>();
    }

    public sealed class SlaWarningModel
    {
        public int AtPercent;
        public List<ActionInvocation> Actions = new List<ActionInvocation>();
    }

    public sealed class ActionModel
    {
        public string Id;
        public string Type;
        public Dictionary<string, object> Raw;
        public bool Async;
        public int MaxAttempts;
        public string Backoff;

        public Dictionary<string, object> Block(string key) => J.Obj(Raw, key);
    }

    public sealed class UserModel
    {
        public string Id;
        public string Name;
        public string ManagerUserId;
        public List<string> RoleIds = new List<string>();
        public string DataverseId;
        public string Email;
        public DateTime? OutOfOfficeFrom;
        public DateTime? OutOfOfficeUntil;
        public string DelegateUserId;
    }

    public sealed class ContactFieldModel
    {
        public string FieldId;
        /// <summary>email | phone</summary>
        public string Kind;
        /// <summary>Column on the case table the field is bound to, when any.</summary>
        public string Column;
        /// <summary>Data path of the binding (e.g. applicant.contact.emailaddress1), when any.</summary>
        public string Path;
    }

    public sealed class TeamModel
    {
        public string Id;
        public string Name;
        public List<string> MemberUserIds = new List<string>();
        public List<string> RoleIds = new List<string>();
        public bool HasQueue;
        public string DataverseId;
    }

    public sealed class FeeModel
    {
        public string Id;
        public double? Amount;
        public string AmountExpression;
        public Dictionary<string, object> When;
    }

    public sealed class WorkflowException : Exception
    {
        public WorkflowException(string message) : base(message) { }
    }
}
