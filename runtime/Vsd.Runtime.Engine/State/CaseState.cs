using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vsd.Runtime.Engine.Json;

namespace Vsd.Runtime.Engine.State
{
    /// <summary>
    /// Everything the engine needs to know about one running case. Persisted as JSON on the case row
    /// (vsd_runtimestate) plus a few query columns (current step, status, next timer due, pinned version).
    /// </summary>
    public sealed class CaseState
    {
        public string CaseId;
        public string ServiceId;
        /// <summary>Pinned definition version. The case always runs on this version unless migrated.</summary>
        public string Version;
        public string Status;
        public string Result;
        public bool IsClosed;
        public string SubmitterUserId;
        public DateTime StartedOn;
        public DateTime? ClosedOn;
        public bool SlaPausedByOutcome;
        public string PendingMigrationVersion;
        public int Sequence;

        /// <summary>Data roots: form, case, applicant, ... (paths form.* / case.* resolve here).</summary>
        public Dictionary<string, object> Data = new Dictionary<string, object>(StringComparer.Ordinal);
        public Dictionary<string, object> Vars = new Dictionary<string, object>(StringComparer.Ordinal);
        public Dictionary<string, StepRecord> Steps = new Dictionary<string, StepRecord>(StringComparer.Ordinal);
        public List<Token> Tokens = new List<Token>();
        public List<SplitInstance> Splits = new List<SplitInstance>();
        public List<JoinState> Joins = new List<JoinState>();
        public List<WorkItem> WorkItems = new List<WorkItem>();
        public List<ApprovalState> Approvals = new List<ApprovalState>();
        public List<SlaInstance> Slas = new List<SlaInstance>();
        public List<TimerRecord> Timers = new List<TimerRecord>();

        // Not persisted: produced by one engine call and flushed by the repository.
        public List<AuditEntry> NewAudit = new List<AuditEntry>();
        public HashSet<string> DirtyPaths = new HashSet<string>(StringComparer.Ordinal);

        public string NextId(string prefix)
        {
            Sequence++;
            return prefix + Sequence.ToString(CultureInfo.InvariantCulture);
        }

        public IEnumerable<Token> ActiveTokens => Tokens.Where(t => t.State == TokenStates.Active);

        public IEnumerable<string> CurrentStepIds => ActiveTokens.Select(t => t.StepId).Distinct();

        public Token Token(string id) => Tokens.FirstOrDefault(t => t.Id == id);

        public StepRecord StepRecord(string stepId)
        {
            if (!Steps.TryGetValue(stepId, out var rec)) Steps[stepId] = rec = new StepRecord();
            return rec;
        }

        public Dictionary<string, object> Root(string name)
        {
            if (Data.TryGetValue(name, out var v) && v is Dictionary<string, object> existing) return existing;
            var created = new Dictionary<string, object>(StringComparer.Ordinal);
            Data[name] = created;
            return created;
        }

        /// <summary>Earliest pending timer; the host schedules the next wake-up from this.</summary>
        public DateTime? NextTimerDue
        {
            get
            {
                var pending = Timers.Where(t => t.State == TimerStates.Pending).ToList();
                return pending.Count == 0 ? (DateTime?)null : pending.Min(t => t.DueOn);
            }
        }

        // ---------------- serialization ----------------

        public string ToJson()
        {
            var map = new Dictionary<string, object>
            {
                ["caseId"] = CaseId,
                ["serviceId"] = ServiceId,
                ["version"] = Version,
                ["status"] = Status,
                ["result"] = Result,
                ["isClosed"] = IsClosed,
                ["submitter"] = SubmitterUserId,
                ["startedOn"] = StartedOn,
                ["closedOn"] = ClosedOn,
                ["slaPausedByOutcome"] = SlaPausedByOutcome,
                ["pendingMigrationVersion"] = PendingMigrationVersion,
                ["seq"] = Sequence,
                ["data"] = Data,
                ["vars"] = Vars,
                ["steps"] = Steps.ToDictionary(k => k.Key, k => (object)k.Value.ToMap()),
                ["tokens"] = Tokens.Select(t => t.ToMap()).ToList(),
                ["splits"] = Splits.Select(s => s.ToMap()).ToList(),
                ["joins"] = Joins.Select(j => j.ToMap()).ToList(),
                ["workItems"] = WorkItems.Select(w => w.ToMap()).ToList(),
                ["approvals"] = Approvals.Select(a => a.ToMap()).ToList(),
                ["slas"] = Slas.Select(s => s.ToMap()).ToList(),
                ["timers"] = Timers.Select(t => t.ToMap()).ToList(),
            };
            return JsonValue.Write(map);
        }

        public static CaseState FromJson(string json)
        {
            var m = (Dictionary<string, object>)JsonValue.Parse(json);
            var s = new CaseState
            {
                CaseId = J.Str(m, "caseId"),
                ServiceId = J.Str(m, "serviceId"),
                Version = J.Str(m, "version"),
                Status = J.Str(m, "status"),
                Result = J.Str(m, "result"),
                IsClosed = J.Bool(m, "isClosed"),
                SubmitterUserId = J.Str(m, "submitter"),
                StartedOn = Ser.Date(m, "startedOn") ?? DateTime.MinValue,
                ClosedOn = Ser.Date(m, "closedOn"),
                SlaPausedByOutcome = J.Bool(m, "slaPausedByOutcome"),
                PendingMigrationVersion = J.Str(m, "pendingMigrationVersion"),
                Sequence = J.Int(m, "seq") ?? 0,
                Data = J.Obj(m, "data") ?? new Dictionary<string, object>(StringComparer.Ordinal),
                Vars = J.Obj(m, "vars") ?? new Dictionary<string, object>(StringComparer.Ordinal),
            };
            var steps = J.Obj(m, "steps");
            if (steps != null)
                foreach (var kv in steps) s.Steps[kv.Key] = State.StepRecord.FromMap(kv.Value as Dictionary<string, object>);
            s.Tokens = J.Objs(m, "tokens").Select(State.Token.FromMap).ToList();
            s.Splits = J.Objs(m, "splits").Select(SplitInstance.FromMap).ToList();
            s.Joins = J.Objs(m, "joins").Select(JoinState.FromMap).ToList();
            s.WorkItems = J.Objs(m, "workItems").Select(WorkItem.FromMap).ToList();
            s.Approvals = J.Objs(m, "approvals").Select(ApprovalState.FromMap).ToList();
            s.Slas = J.Objs(m, "slas").Select(SlaInstance.FromMap).ToList();
            s.Timers = J.Objs(m, "timers").Select(TimerRecord.FromMap).ToList();
            return s;
        }
    }

    internal static class Ser
    {
        public static DateTime? Date(object node, string key)
        {
            var s = J.Str(node, key);
            if (string.IsNullOrEmpty(s)) return null;
            return DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        }

        public static object D(DateTime? d) => d;
    }

    public sealed class StepRecord
    {
        public int Visits;
        public string Outcome;
        public string Assignee;
        public string CompletedBy;
        public DateTime? CompletedOn;
        public string Comment;

        public Dictionary<string, object> ToMap() => new Dictionary<string, object>
        {
            ["visits"] = Visits, ["outcome"] = Outcome, ["assignee"] = Assignee, ["completedBy"] = CompletedBy,
            ["completedOn"] = Ser.D(CompletedOn), ["comment"] = Comment,
        };

        public static StepRecord FromMap(Dictionary<string, object> m) => new StepRecord
        {
            Visits = J.Int(m, "visits") ?? 0, Outcome = J.Str(m, "outcome"), Assignee = J.Str(m, "assignee"),
            CompletedBy = J.Str(m, "completedBy"), CompletedOn = Ser.Date(m, "completedOn"), Comment = J.Str(m, "comment"),
        };
    }

    public static class TokenStates
    {
        public const string Active = "active";
        public const string Completed = "completed";
        public const string Cancelled = "cancelled";
    }

    /// <summary>A position in the journey. Parallel branches each have their own token.</summary>
    public sealed class Token
    {
        public string Id;
        public string StepId;
        public string State = TokenStates.Active;
        public DateTime EnteredOn;
        public string SplitId;
        public string Branch;
        /// <summary>True while an async action (integration) is outstanding for an automated step.</summary>
        public bool AwaitingCallback;

        public Dictionary<string, object> ToMap() => new Dictionary<string, object>
        {
            ["id"] = Id, ["stepId"] = StepId, ["state"] = State, ["enteredOn"] = EnteredOn, ["splitId"] = SplitId,
            ["branch"] = Branch, ["awaitingCallback"] = AwaitingCallback,
        };

        public static Token FromMap(Dictionary<string, object> m) => new Token
        {
            Id = J.Str(m, "id"), StepId = J.Str(m, "stepId"), State = J.Str(m, "state"),
            EnteredOn = Ser.Date(m, "enteredOn") ?? DateTime.MinValue, SplitId = J.Str(m, "splitId"),
            Branch = J.Str(m, "branch"), AwaitingCallback = J.Bool(m, "awaitingCallback"),
        };
    }

    public sealed class SplitInstance
    {
        public string Id;
        public string SplitStepId;
        public string ParentSplitId;
        public string ParentBranch;
        public List<string> Branches = new List<string>();
        public bool Closed;

        public Dictionary<string, object> ToMap() => new Dictionary<string, object>
        {
            ["id"] = Id, ["splitStepId"] = SplitStepId, ["parentSplitId"] = ParentSplitId, ["parentBranch"] = ParentBranch,
            ["branches"] = Branches, ["closed"] = Closed,
        };

        public static SplitInstance FromMap(Dictionary<string, object> m) => new SplitInstance
        {
            Id = J.Str(m, "id"), SplitStepId = J.Str(m, "splitStepId"), ParentSplitId = J.Str(m, "parentSplitId"),
            ParentBranch = J.Str(m, "parentBranch"), Branches = J.Strs(m, "branches"), Closed = J.Bool(m, "closed"),
        };
    }

    public sealed class JoinState
    {
        public string JoinStepId;
        public string SplitId;
        public List<string> Arrived = new List<string>();
        public bool Fired;

        public Dictionary<string, object> ToMap() => new Dictionary<string, object>
        {
            ["joinStepId"] = JoinStepId, ["splitId"] = SplitId, ["arrived"] = Arrived, ["fired"] = Fired,
        };

        public static JoinState FromMap(Dictionary<string, object> m) => new JoinState
        {
            JoinStepId = J.Str(m, "joinStepId"), SplitId = J.Str(m, "splitId"), Arrived = J.Strs(m, "arrived"), Fired = J.Bool(m, "fired"),
        };
    }

    public static class WorkItemStates
    {
        public const string Open = "open";
        public const string Completed = "completed";
        public const string Cancelled = "cancelled";
    }

    public static class WorkItemKinds
    {
        public const string Task = "task";
        public const string Approval = "approval";
        public const string Vote = "vote";
    }

    /// <summary>One unit of work for a person or queue (task, approval level, committee vote).</summary>
    public sealed class WorkItem
    {
        public string Id;
        public string TokenId;
        public string StepId;
        public string Kind = WorkItemKinds.Task;
        public string State = WorkItemStates.Open;
        public string AssigneeUserId;
        public string TeamId;
        public string Queue;
        public bool ClaimRequired;
        public bool AssignedToApplicant;
        public bool AssignedToSystem;
        public string ApprovalLevelId;
        public string Outcome;
        public string CompletedBy;
        public string Comment;
        public bool Escalated;
        public DateTime CreatedOn;
        public DateTime? CompletedOn;

        public Dictionary<string, object> ToMap() => new Dictionary<string, object>
        {
            ["id"] = Id, ["tokenId"] = TokenId, ["stepId"] = StepId, ["kind"] = Kind, ["state"] = State,
            ["assignee"] = AssigneeUserId, ["teamId"] = TeamId, ["queue"] = Queue, ["claim"] = ClaimRequired,
            ["applicant"] = AssignedToApplicant, ["system"] = AssignedToSystem, ["levelId"] = ApprovalLevelId,
            ["outcome"] = Outcome, ["completedBy"] = CompletedBy, ["comment"] = Comment, ["escalated"] = Escalated,
            ["createdOn"] = CreatedOn, ["completedOn"] = Ser.D(CompletedOn),
        };

        public static WorkItem FromMap(Dictionary<string, object> m) => new WorkItem
        {
            Id = J.Str(m, "id"), TokenId = J.Str(m, "tokenId"), StepId = J.Str(m, "stepId"), Kind = J.Str(m, "kind"),
            State = J.Str(m, "state"), AssigneeUserId = J.Str(m, "assignee"), TeamId = J.Str(m, "teamId"),
            Queue = J.Str(m, "queue"), ClaimRequired = J.Bool(m, "claim"), AssignedToApplicant = J.Bool(m, "applicant"),
            AssignedToSystem = J.Bool(m, "system"), ApprovalLevelId = J.Str(m, "levelId"), Outcome = J.Str(m, "outcome"),
            CompletedBy = J.Str(m, "completedBy"), Comment = J.Str(m, "comment"), Escalated = J.Bool(m, "escalated"),
            CreatedOn = Ser.Date(m, "createdOn") ?? DateTime.MinValue, CompletedOn = Ser.Date(m, "completedOn"),
        };
    }

    public sealed class ApprovalState
    {
        public string TokenId;
        public string PolicyId;
        public List<string> Levels = new List<string>();
        public int CurrentIndex;
        public List<string> Members = new List<string>();
        public Dictionary<string, object> Votes = new Dictionary<string, object>(StringComparer.Ordinal);
        public bool Done;

        public Dictionary<string, object> ToMap() => new Dictionary<string, object>
        {
            ["tokenId"] = TokenId, ["policyId"] = PolicyId, ["levels"] = Levels, ["index"] = CurrentIndex,
            ["members"] = Members, ["votes"] = Votes, ["done"] = Done,
        };

        public static ApprovalState FromMap(Dictionary<string, object> m) => new ApprovalState
        {
            TokenId = J.Str(m, "tokenId"), PolicyId = J.Str(m, "policyId"), Levels = J.Strs(m, "levels"),
            CurrentIndex = J.Int(m, "index") ?? 0, Members = J.Strs(m, "members"),
            Votes = J.Obj(m, "votes") ?? new Dictionary<string, object>(StringComparer.Ordinal), Done = J.Bool(m, "done"),
        };
    }

    public sealed class SlaInstance
    {
        public string Id;
        public string PolicyId;
        /// <summary>Token id for step SLAs, approval work item id for level SLAs, null for the case SLA.</summary>
        public string TokenId;
        public string WorkItemId;
        public string StepId;
        public DateTime StartedOn;
        public double TargetMinutes;
        public double ConsumedMinutes;
        public DateTime? RunningSince;
        public DateTime DueOn;
        public List<string> WarningsFired = new List<string>();
        public bool Breached;
        public bool Stopped;

        public bool IsPaused => !Stopped && RunningSince == null;

        public Dictionary<string, object> ToMap() => new Dictionary<string, object>
        {
            ["id"] = Id, ["policyId"] = PolicyId, ["tokenId"] = TokenId, ["workItemId"] = WorkItemId, ["stepId"] = StepId,
            ["startedOn"] = StartedOn, ["target"] = TargetMinutes, ["consumed"] = ConsumedMinutes,
            ["runningSince"] = Ser.D(RunningSince), ["dueOn"] = DueOn, ["warnings"] = WarningsFired,
            ["breached"] = Breached, ["stopped"] = Stopped,
        };

        public static SlaInstance FromMap(Dictionary<string, object> m) => new SlaInstance
        {
            Id = J.Str(m, "id"), PolicyId = J.Str(m, "policyId"), TokenId = J.Str(m, "tokenId"), WorkItemId = J.Str(m, "workItemId"),
            StepId = J.Str(m, "stepId"), StartedOn = Ser.Date(m, "startedOn") ?? DateTime.MinValue,
            TargetMinutes = J.Num(m, "target") ?? 0, ConsumedMinutes = J.Num(m, "consumed") ?? 0,
            RunningSince = Ser.Date(m, "runningSince"), DueOn = Ser.Date(m, "dueOn") ?? DateTime.MinValue,
            WarningsFired = J.Strs(m, "warnings"), Breached = J.Bool(m, "breached"), Stopped = J.Bool(m, "stopped"),
        };
    }

    public static class TimerKinds
    {
        public const string Boundary = "boundary";
        public const string StepTimer = "stepTimer";
        public const string PaymentWindow = "paymentWindow";
        public const string SlaWarning = "slaWarning";
        public const string SlaBreach = "slaBreach";
        public const string JoinTimeout = "joinTimeout";
    }

    public static class TimerStates
    {
        public const string Pending = "pending";
        public const string Fired = "fired";
        public const string Cancelled = "cancelled";
    }

    public sealed class TimerRecord
    {
        public string Id;
        public string Kind;
        public DateTime DueOn;
        public string State = TimerStates.Pending;
        public string TokenId;
        /// <summary>Boundary timer id, SLA instance id or split id depending on kind.</summary>
        public string Ref;
        /// <summary>Warning percent for SLA warnings, join step id for join timeouts.</summary>
        public string Arg;

        public Dictionary<string, object> ToMap() => new Dictionary<string, object>
        {
            ["id"] = Id, ["kind"] = Kind, ["dueOn"] = DueOn, ["state"] = State, ["tokenId"] = TokenId, ["ref"] = Ref, ["arg"] = Arg,
        };

        public static TimerRecord FromMap(Dictionary<string, object> m) => new TimerRecord
        {
            Id = J.Str(m, "id"), Kind = J.Str(m, "kind"), DueOn = Ser.Date(m, "dueOn") ?? DateTime.MinValue,
            State = J.Str(m, "state"), TokenId = J.Str(m, "tokenId"), Ref = J.Str(m, "ref"), Arg = J.Str(m, "arg"),
        };
    }

    public sealed class AuditEntry
    {
        public DateTime At;
        public string CaseId;
        public string Event;
        public string StepId;
        public string UserId;
        public string Detail;
        public string Version;

        public override string ToString() => Event + (StepId == null ? "" : "@" + StepId) + (Detail == null ? "" : " " + Detail);
    }

    public static class AuditEvents
    {
        public const string CaseStarted = "caseStarted";
        public const string StepEntered = "stepEntered";
        public const string StepCompleted = "stepCompleted";
        public const string TransitionTaken = "transitionTaken";
        public const string Assigned = "assigned";
        public const string Unassigned = "unassigned";
        public const string Claimed = "claimed";
        public const string ApprovalDecision = "approvalDecision";
        public const string ActionExecuted = "actionExecuted";
        public const string ActionQueued = "actionQueued";
        public const string ActionFailed = "actionFailed";
        public const string ActionSkipped = "actionSkipped";
        public const string TimerFired = "timerFired";
        public const string SlaStarted = "slaStarted";
        public const string SlaPaused = "slaPaused";
        public const string SlaResumed = "slaResumed";
        public const string SlaWarning = "slaWarning";
        public const string SlaBreached = "slaBreached";
        public const string Escalated = "escalated";
        public const string JoinArrived = "joinArrived";
        public const string JoinFired = "joinFired";
        public const string BranchCancelled = "branchCancelled";
        public const string LoopExceeded = "loopExceeded";
        public const string VersionMigrated = "versionMigrated";
        public const string CaseClosed = "caseClosed";
        public const string FieldUpdated = "fieldUpdated";
    }
}
