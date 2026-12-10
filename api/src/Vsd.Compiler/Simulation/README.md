# Simulation (workstream 5)

`SimulationEngine.Run(definition, input)` walks a sample application through a service definition and
returns a step-by-step trace (assignee, outcome, rules with actual values, actions fired, SLA due dates).
Nothing is persisted. API: `POST /api/simulations/run` with `{ "definition": {...}, "input": {...} }`.

## The rules core is shared with the Dataverse runtime

The rules core lives in its own netstandard2.0 project, `api/src/Vsd.Rules` (namespace
`Vsd.Compiler.Simulation.Rules`). The compiler and `runtime/Vsd.Runtime.Engine` reference it; the net462
plug-in assembly source-links the same files so it still registers as a single assembly:

```xml
<Compile Include="..\..\api\src\Vsd.Rules\*.cs" LinkBase="Rules" />
```

Keep it portable: no System.Text.Json, records, `init`, tuples, ranges or .NET Core-only APIs.

| File | What |
|---|---|
| `RuleValues` | value normalization and compare operators |
| `ConditionEvaluator` | `and/or/not/compare/expr/always` over `RuleCondition`, returns a `RuleTrace` |
| `RuleExpression` | expression language for `expr`, variables, fee amounts, assignment expressions |
| `IsoDuration`, `WorkingCalendar` | ISO 8601 durations and working-time arithmetic (SLA, timers) |

Semantics in short: missing paths are null; `eq` compares numbers (and numeric strings) numerically,
ISO dates as dates, otherwise ordinal case-sensitive strings; `gt/ge/lt/le` are false when either side is
null; `in/notIn` take an array (any element when the left side is an array); `between` is inclusive;
`and([])` = true, `or([])` = false, `not` negates the AND of its children. Errors make a rule false and are
reported in the trace.

## Engine semantics

- Transitions: outcomeId null or equal to the outcome, condition null or true; priority ascending (null
  last) then document order; `isDefault` only when nothing else matched. Decisions `firstMatch` take the
  first; `allMatches` and `parallelSplit` take every match.
- Loop guard: the (maxIterations + 1)th entry routes to `onExceededStepId`.
- Joins: all / any / quorum over the branches of their split; `cancelRemaining` cancels the rest. A
  loop-back out of a branch cancels its sibling branches.
- Approvals: levels filtered by `when`; sequential stops at the first non-approve; parallel rejects on any
  reject; committee uses quorum, reject rule and the chair on a tie. Override one level or member with
  outcome key `"<stepId>#<levelId|userId>"`.
- Assignment: round-robin, least loaded (input workload + this run), team queue, by field value, specific
  user, manager, previous assignee, expression, fallback strategies. Out-of-office users go to their
  delegate (or are skipped). A revisited step returns to the same user.
- Time: human steps take `defaultStepDuration` (P1D) on the case calendar; SLA due dates use the policy
  calendar; outcomes with `pausesSla` resume the remaining SLA on the next visit; boundary timers fire
  when a step takes longer than `after`. Automated steps accept outcome `@fallback`.
