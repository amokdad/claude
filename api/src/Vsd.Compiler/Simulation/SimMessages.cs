using System.Text.RegularExpressions;

namespace Vsd.Compiler.Simulation;

/// <summary>
/// Reason codes and their English templates. The web UI keeps the matching en/ar templates
/// (web/src/features/simulate/messages.ts); keep both lists in sync.
/// </summary>
public static partial class SimMessages
{
    public static readonly IReadOnlyDictionary<string, string> Templates = new Dictionary<string, string>
    {
        ["case.started"] = "Case submitted by {who}.",
        ["case.notEligible"] = "The sample applicant does not meet the eligibility rule; the portal would block this submission.",
        ["assign.submitter"] = "Assigned to the applicant who submitted ({who}).",
        ["assign.system"] = "Automated step handled by the system.",
        ["assign.specificUser"] = "Specific user {user}.",
        ["assign.roundRobin"] = "Round-robin in {team}: next in rotation is {user}.",
        ["assign.leastLoaded"] = "Least loaded in {team}: {user} has {load} open cases.",
        ["assign.teamQueue"] = "Placed in the {queue} queue; the first member to claim it owns it.",
        ["assign.byFieldValue"] = "{field} = {value} → {strategy}.",
        ["assign.byFieldValueDefault"] = "{field} = {value} matched no mapping → default {strategy}.",
        ["assign.manager"] = "Manager of the submitter: {user}.",
        ["assign.previous"] = "Same person as on {step}: {user}.",
        ["assign.expression"] = "Assignment expression returned {value}.",
        ["assign.sticky"] = "Back to {user}, who handled this step before.",
        ["assign.delegate"] = "{user} is out of office, so it goes to the delegate {delegate}.",
        ["assign.skipOoo"] = "{user} is out of office and was skipped.",
        ["assign.oooNoDelegate"] = "{user} is out of office and has no delegate; assigned anyway.",
        ["assign.fallback"] = "{strategy} found nobody → fallback {fallback}.",
        ["assign.none"] = "No assignee: {detail}.",
        ["outcome.chosen"] = "Outcome: {outcome}.",
        ["outcome.assumed"] = "No outcome chosen for visit {visit}; assumed {outcome}.",
        ["outcome.invalid"] = "Outcome {outcome} does not exist on this step; used {fallback}.",
        ["decision.matched"] = "Rule {rule} matched → {to}.",
        ["decision.default"] = "No rule matched → default path to {to}.",
        ["decision.allMatches"] = "{count} rules matched; all paths run in parallel.",
        ["transition.none"] = "No transition leaves this step for outcome {outcome}; the case is stuck.",
        ["split.branches"] = "Split into {count} parallel branches: {steps}.",
        ["join.released"] = "Join ({mode}): {arrived} of {expected} branches arrived → continue.",
        ["join.timeout"] = "Join waited longer than {timeout} → {action}.",
        ["join.noSplit"] = "Join reached outside a parallel split; passing through.",
        ["parallel.cancelled"] = "Branch cancelled: {why}.",
        ["parallel.exit"] = "Loop-back from a parallel branch: the other branches are cancelled.",
        ["loop.exceeded"] = "Visited {visits} times, over the limit of {max} → {to}.",
        ["timer.fired"] = "Timer {timer} fired after {after}; actions ran, the step continues.",
        ["timer.interrupt"] = "Timer {timer} fired after {after} before the step finished → {to}.",
        ["sla.due"] = "SLA {policy} ({target}): due {due}.",
        ["sla.resumed"] = "SLA {policy} resumed with {remaining} working hours left.",
        ["sla.paused"] = "SLA {policy} paused by outcome {outcome}.",
        ["sla.warning"] = "SLA {policy} passed {percent}%.",
        ["sla.breached"] = "SLA {policy} breached: due {due}, finished {done}.",
        ["approval.levelSkipped"] = "Level {level} skipped: its condition is not met.",
        ["approval.levelIncluded"] = "Level {level} required: its condition is met.",
        ["approval.levelDecision"] = "Level {level}: {user} → {decision}.",
        ["approval.notNeeded"] = "Level {level} not needed: an earlier level decided {decision}.",
        ["approval.noLevels"] = "No approval level applies; the step is handled as a single task.",
        ["approval.committee"] = "Committee {team}: {approvals} approve, {rejects} reject, quorum {quorum} ({rule}) → {result}.",
        ["approval.chairCasting"] = "Tie broken by the chair {user}.",
        ["automated.fallback"] = "Integration failed → fallback to {to}.",
        ["automated.ran"] = "Ran {count} automated action(s).",
        ["payment.invoice"] = "Invoice of {amount} {currency}: {fees}.",
        ["subprocess.notSimulated"] = "Sub-process {name} starts here; its own steps are not simulated.",
        ["timer.wait"] = "Waits {duration}.",
        ["case.ended"] = "Case closed: {result}.",
        ["case.stuck"] = "The case cannot move on from here.",
        ["case.maxSteps"] = "Stopped after {max} steps; check for an endless loop.",
        ["rule.error"] = "Rule error in {where}: {error}.",
        ["step.unknown"] = "Step {step} does not exist.",
        ["calendar.timezone"] = "Time zone {tz} is unknown; using UTC.",
    };

    public static SimMessage Create(string code, params (string Key, object? Value)[] args)
    {
        var dict = args.ToDictionary(a => a.Key, a => a.Value?.ToString() ?? "");
        var template = Templates.TryGetValue(code, out var t) ? t : code;
        var text = Placeholder().Replace(template, m => dict.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
        return new SimMessage { Code = code, Args = dict, Text = text };
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();
}
