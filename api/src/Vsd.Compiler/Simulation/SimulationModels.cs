using System.Text.Json.Nodes;
using Vsd.Compiler.Simulation.Rules;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Simulation;

/// <summary>A sample application to run through a service definition. Every field is optional.</summary>
public sealed class SimulationInput
{
    /// <summary>
    /// Sample data addressed by rule paths: <c>{ "form": {...}, "applicant": {...}, "user": {...}, "case": {...} }</c>.
    /// Nested objects and flat dotted keys (<c>"form.activity.riskLevel": "high"</c>) both work.
    /// <c>var.&lt;id&gt;</c> entries override computed variables.
    /// </summary>
    public JsonObject? Data { get; set; }

    /// <summary>
    /// Chosen outcome ids per step, one per visit (<c>"review": ["returnForInfo", "recommend"]</c>).
    /// Approval levels and committee members can be overridden with <c>"approve#l2"</c> or <c>"approve#uSara"</c>.
    /// Automated steps accept <c>"@fallback"</c> to simulate a failed integration. Missing visits use the default outcome.
    /// </summary>
    public Dictionary<string, List<string>>? Outcomes { get; set; }

    /// <summary>How long each human step takes (ISO 8601 on the case calendar). Default <see cref="DefaultStepDuration"/>.</summary>
    public Dictionary<string, string>? Durations { get; set; }

    /// <summary>Default time a person takes on a step, on the working calendar. Default P1D.</summary>
    public string? DefaultStepDuration { get; set; }

    /// <summary>When the applicant submits. Default: now.</summary>
    public DateTimeOffset? StartAt { get; set; }

    /// <summary>Open cases per user id, for least-loaded assignment. Assignments made during the run are added.</summary>
    public Dictionary<string, int>? Workload { get; set; }

    /// <summary>Extra users treated as out of office for the whole run (on top of the org model).</summary>
    public List<string>? OutOfOfficeUserIds { get; set; }

    /// <summary>Safety limit on processed steps. Default 200.</summary>
    public int? MaxSteps { get; set; }
}

public sealed class SimulationResult
{
    /// <summary>completed | stuck | maxStepsExceeded | invalid</summary>
    public string Status { get; set; } = "completed";
    public string? EndStepId { get; set; }
    /// <summary>end.result of the end step reached: success, rejected, cancelled, withdrawn, error.</summary>
    public string? EndResult { get; set; }
    public string? CaseStatus { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
    /// <summary>Working days between submission and the end, on the case calendar.</summary>
    public double WorkingDays { get; set; }
    public string? TimeZone { get; set; }
    public List<TraceEntry> Trace { get; set; } = [];
    public SimulationPath Path { get; set; } = new();
    public Dictionary<string, object?> Variables { get; set; } = [];
    public List<FeeLine> Fees { get; set; } = [];
    public double TotalFee { get; set; }
    public string? Currency { get; set; }
    public SlaInfo? ServiceSla { get; set; }
    public List<SimMessage> Warnings { get; set; } = [];
}

/// <summary>Steps and transitions taken, for highlighting on the journey canvas.</summary>
public sealed class SimulationPath
{
    public List<string> StepIds { get; set; } = [];
    public List<string> TransitionIds { get; set; } = [];
}

/// <summary>One step visit (or a cancellation) in the order it happened.</summary>
public sealed class TraceEntry
{
    public int Seq { get; set; }
    /// <summary>step | cancel | end</summary>
    public string Kind { get; set; } = "step";
    public string? StepId { get; set; }
    public string? StepType { get; set; }
    public LocalizedText? StepName { get; set; }
    /// <summary>Parallel branch label (the first step of the branch), null on the main path.</summary>
    public string? Branch { get; set; }
    public int Visit { get; set; } = 1;
    public DateTimeOffset EnteredAt { get; set; }
    public DateTimeOffset CompletedAt { get; set; }
    public string? Status { get; set; }
    public string? OutcomeId { get; set; }
    public LocalizedText? OutcomeLabel { get; set; }
    /// <summary>True when no outcome was chosen for this visit and the default was used.</summary>
    public bool OutcomeAssumed { get; set; }
    public Assignee? Assignee { get; set; }
    public List<SimMessage> Reasons { get; set; } = [];
    /// <summary>Conditions evaluated at this step (transition rules, decision rules), with actual values.</summary>
    public List<RuleCheck> Rules { get; set; } = [];
    public List<ActionFired> Actions { get; set; } = [];
    public SlaInfo? Sla { get; set; }
    public List<ApprovalLevelTrace>? Approval { get; set; }
    /// <summary>Transitions taken out of this step (several for a split).</summary>
    public List<TransitionTaken> Next { get; set; } = [];
}

public sealed class TransitionTaken
{
    public string? TransitionId { get; set; }
    public string ToStepId { get; set; } = "";
}

/// <summary>A condition that was evaluated, labelled with what it guards.</summary>
public sealed class RuleCheck
{
    /// <summary>transition | level | action | fee | sla</summary>
    public string Source { get; set; } = "transition";
    public string? Id { get; set; }
    public LocalizedText? Label { get; set; }
    public bool Matched { get; set; }
    public RuleTrace Trace { get; set; } = new();
}

/// <summary>A reason in the trace. <see cref="Code"/> + <see cref="Args"/> let the UI render en/ar; <see cref="Text"/> is the English fallback.</summary>
public sealed class SimMessage
{
    public string Code { get; set; } = "";
    public Dictionary<string, string> Args { get; set; } = [];
    public string Text { get; set; } = "";
}

public sealed class Assignee
{
    /// <summary>user | queue | applicant | system | none</summary>
    public string Kind { get; set; } = "none";
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? TeamId { get; set; }
    public string? StrategyId { get; set; }
    /// <summary>Set when the task went to a delegate because this user was out of office.</summary>
    public string? DelegatedFromUserId { get; set; }
}

public sealed class ActionFired
{
    public string ActionId { get; set; } = "";
    public string? Name { get; set; }
    public string? Type { get; set; }
    /// <summary>onEnter | onExit | automated | timer | slaWarning | slaBreach</summary>
    public string Trigger { get; set; } = "";
    public bool Skipped { get; set; }
    public string? Detail { get; set; }
}

public sealed class SlaInfo
{
    public string PolicyId { get; set; } = "";
    public string? Name { get; set; }
    public string? Target { get; set; }
    public string? CalendarId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset DueAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public bool Breached { get; set; }
    /// <summary>Working time the clock was paused (minutes).</summary>
    public double PausedMinutes { get; set; }
    /// <summary>Percent of the target used when the step finished.</summary>
    public double UsedPercent { get; set; }
}

public sealed class ApprovalLevelTrace
{
    public string LevelId { get; set; } = "";
    public LocalizedText? Name { get; set; }
    public bool Included { get; set; }
    public RuleTrace? When { get; set; }
    public Assignee? Assignee { get; set; }
    /// <summary>approve | reject | return | notNeeded</summary>
    public string? Decision { get; set; }
    public List<CommitteeVote>? Votes { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}

public sealed class CommitteeVote
{
    public string UserId { get; set; } = "";
    public string? Name { get; set; }
    public string Vote { get; set; } = "";
    public bool IsChair { get; set; }
}

public sealed class FeeLine
{
    public string FeeId { get; set; } = "";
    public LocalizedText? Name { get; set; }
    public bool Applies { get; set; }
    public double Amount { get; set; }
    public double Vat { get; set; }
    public string? Currency { get; set; }
    public RuleTrace? When { get; set; }
    public string? Error { get; set; }
}
