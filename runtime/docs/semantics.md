# Runtime semantics

The Dataverse runtime and the designer simulator (workstream 5) must make the same decisions for the same
definition and data. This file is the reference for both. Code: `Vsd.Runtime.Engine/Rules` and `Vsd.Runtime.Engine/Engine`.

## Paths

| Path | Resolves to |
|---|---|
| `form.*`, `case.*`, `applicant.*`, any other root | Case data (`case.*` is refreshed from the regarding record on every command) |
| `case.status`, `case.id`, `case.version`, `case.submitter`, `case.result` | Built in |
| `var.<id>` | Value set by an action, else the bound path, else the computed `expression`, else `defaultValue` |
| `step.<id>.outcome` / `assignee` / `completedBy` / `visits` / `comment` | Latest record for that step |
| `user.id`, `user.roles`, `user.manager` | Acting user (definition org ids) |
| `fees` | Applicable fees `[{id, amount}]` (`when` true; `amount` or `amountExpression`) |

Missing values are `null`. A path that crosses a list projects the rest over its items (`fees.amount` → `[1500, 10]`).

## Conditions

- `and([]) = true`, `or([]) = false`, `not` = negation of the AND of its children, `always` = true, a missing condition = true.
- `compare`: right side is a literal, `rightRef`, or `{"ref": path}`.
- `eq` / `ne`: `null` equals only `null`; numbers and numeric strings compare numerically; booleans by value
  (`"true"` equals `true`); ISO dates compare as instants when both sides parse; otherwise strings compare
  ordinal and case-sensitive.
- `gt` / `ge` / `lt` / `le`: false when either side is `null` or the values are not comparable.
- `in` / `notIn`: right is an array; a list on the left matches when any element is in the right list.
- `contains`: substring for strings, element for lists. `startsWith` / `endsWith`: ordinal.
- `isEmpty`: `null`, blank string or empty list. `between`: `[min, max]` inclusive. `matches`: .NET / ECMAScript-compatible regex.
- `expr`: the expression below, then truthiness (`null`, `false`, `0`, `""`, `"false"`, empty list are false).

## Expressions

Literals (`1.5`, `'text'`, `"text"`, `true`, `false`, `null`, ISO durations `P30D`), paths, `||`, `&&`, `==`, `!=`,
`<`, `<=`, `>`, `>=`, `+`, `-`, `*`, `/`, `%`, unary `!` and `-`, parentheses. No ternary.
`date ± duration` → date; `date - date` → days; `string + x` → concatenation; division by zero → `null`.
Functions: `sum`, `min`, `max`, `count`, `len`, `coalesce`, `now`, `today`, `addDays`, `addMonths`, `addYears`,
`round(x, digits)`, `abs`, `lower`, `upper`, `contains`, `isEmpty`.

## Transitions

1. Candidates: transitions from the step whose `outcomeId` is empty or equals the outcome.
2. Order: `priority` ascending (empty last), then document order.
3. Matches: non-default candidates whose condition holds; if none, default candidates whose condition holds.
4. `decision` with `firstMatch` and every ordinary step take one match (an outcome-specific transition wins over
   a generic one). `parallelSplit` and `decision` with `allMatches` take every match and fork one branch each.
5. No match is an error: the command is rejected and nothing is saved.

Loop guard: entering a step for the `(maxIterations + 1)`th time routes to `onExceededStepId` instead.

## Parallel

- A split creates one branch per selected transition. A join counts distinct branches of the split named by
  `join.splitStepId` (nearest enclosing split when omitted): `all` = every branch, `any` = 1, `quorum` = `quorum`.
- When the join fires, `cancelRemaining` cancels the other branches (work items closed, SLAs stopped);
  otherwise they run on and later arrivals are ignored.
- `join.timeout` starts with the split. `onTimeout`: `continue` fires the join with what arrived and cancels the
  rest, `escalate` flags open branch work as escalated, `fail` closes the case with result `error`.
- A transition marked `isLoopBack` that leaves a branch (e.g. inspection failed → review) abandons the parallel
  region: sibling branches are cancelled.

## Approvals

- `single`: first applicable level. `sequential`: applicable levels (`when` true at step entry) one after another.
  `parallel`: all applicable levels at once; every level must approve. No applicable level = approved.
- Any `reject` / `return` ends the step with `rejectOutcomeId` / `returnOutcomeId`. Reject needs a comment when
  `requireCommentOnReject` (default true).
- `committee`: one vote per member (`memberUserIds` ∪ team members). Quorum: `count` (quorumValue), `percent`,
  `all`, `majority` (n/2+1). Reject rule: `anyReject` (first reject), `quorumReject` (rejects ≥ quorum),
  `majorityReject` (rejects ≥ n/2+1). When everyone has voted and neither is met: a tie is decided by the chair's
  vote, anything else is a rejection.

## Assignment

`specificUser`, `teamQueue` (claim when `claimMode = claim`), `roundRobin` (team/role members, pointer per
strategy), `leastLoaded` (fewest open items, first on tie), `byFieldValue` (first matching `valueMap` row, else
the default row), `managerOfSubmitter`, `previousAssignee`, `submitter` (applicant), `approvalChain` (manager of
the last approver), `system`, `expression` (yields a user id). Out-of-office users are skipped by round-robin and
least-loaded and replaced by their delegate elsewhere (`useOutOfOfficeDelegates`, default on). An empty result
uses `fallbackStrategyId`. A revisited task step (loop-back) goes back to the person who handled it last,
unless they are now out of office.

## SLA and timers

- Durations on a calendar: `Y`/`M` add calendar time; `W`, `D`, `H`, `M`, `S` count working time, one day = one
  working window, holidays and non-working days skipped, in the calendar's time zone. No calendar = 24×7.
- Step SLAs start on step entry and stop when the step ends; the case SLA (`serviceSlaPolicyId`) runs until the case
  closes; level SLAs run per approval level.
- An SLA pauses while `case.status` is in `pauseOnStatuses`, while `pauseWhen` holds, and (case SLA) after an
  outcome with `pausesSla` until the next step completes. On resume the due date is recomputed from the remaining
  working time.
- Warnings fire at `atPercent` of the target, breach at 100%; each runs its actions once.
- Boundary timers: `interrupting` leaves the step for `targetStepId`, otherwise actions run and the step stays.
  Timer steps wait for `duration` or `until`. Payment steps take `failureOutcomeId` when `paymentWindow` expires.

## Actions

`when` is checked first. Synchronous failures are retried up to `retry.maxAttempts`; an automated step whose
action still fails goes to `automated.fallbackStepId`. `async` integrations are queued and the automated step waits
for the callback; its `responseMapping` may set `step.<id>.outcome`, otherwise the step's first outcome is used.
