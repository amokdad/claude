// Validates every sample definition against the schema, plus cross-reference checks
// (step/form/strategy ids that JSON Schema alone cannot enforce).
import { readFileSync, readdirSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import Ajv from 'ajv';
import addFormats from 'ajv-formats';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const schema = JSON.parse(readFileSync(join(root, 'schema', 'service-definition.schema.json'), 'utf8'));
const ajv = new Ajv({ allErrors: true, strict: false });
addFormats(ajv);
const validate = ajv.compile(schema);

export function crossCheck(def) {
  const errs = [];
  const ids = (arr, key = 'id') => new Set((arr ?? []).map((x) => x[key]));
  const dup = (arr, what, key = 'id') => {
    const seen = new Set();
    for (const x of arr ?? []) { if (seen.has(x[key])) errs.push(`duplicate ${what} id '${x[key]}'`); seen.add(x[key]); }
  };
  const j = def.journey;
  dup(j.steps, 'step'); dup(j.transitions, 'transition'); dup(def.forms, 'form');
  dup(def.assignmentStrategies, 'assignment strategy'); dup(def.actions, 'action');
  const steps = ids(j.steps), forms = ids(def.forms), strategies = ids(def.assignmentStrategies);
  const approvals = ids(def.approvalPolicies), slas = ids(def.sla?.policies), actions = ids(def.actions);
  const fees = ids(def.fees), roles = ids(def.org?.roles), statuses = ids(j.statusModel);
  const need = (set, id, what, where) => { if (id !== undefined && !set.has(id)) errs.push(`${where}: unknown ${what} '${id}'`); };
  need(steps, j.startStepId, 'step', 'journey.startStepId');
  for (const s of j.steps) {
    const w = `step '${s.id}'`;
    need(forms, s.formId, 'form', w); need(strategies, s.assignmentStrategyId, 'assignment strategy', w);
    need(approvals, s.approvalPolicyId, 'approval policy', w); need(slas, s.slaPolicyId, 'SLA policy', w);
    need(roles, s.actorRoleId, 'role', w); need(statuses, s.status, 'status', w);
    if (s.type === 'approval' && !s.approvalPolicyId) errs.push(`${w}: approval step needs approvalPolicyId`);
    if (s.type === 'parallelJoin' && !s.join) errs.push(`${w}: parallelJoin needs join config`);
    if (s.type === 'payment' && !s.payment) errs.push(`${w}: payment step needs payment config`);
    for (const f of s.payment?.feeIds ?? []) need(fees, f, 'fee', w);
    for (const a of [...(s.onEnter ?? []), ...(s.onExit ?? []), ...(s.timers ?? []).flatMap((t) => t.actions ?? [])]) need(actions, a.actionId, 'action', w);
    for (const a of s.automated?.actionIds ?? []) need(actions, a, 'action', w);
    need(steps, s.loop?.onExceededStepId, 'step', w); need(steps, s.join?.splitStepId, 'step', w);
  }
  const outcomesByStep = new Map(j.steps.map((s) => [s.id, ids(s.outcomes)]));
  for (const t of j.transitions) {
    const w = `transition '${t.id}'`;
    need(steps, t.from, 'step', w); need(steps, t.to, 'step', w);
    if (t.outcomeId && outcomesByStep.has(t.from)) need(outcomesByStep.get(t.from), t.outcomeId, 'outcome', w);
  }
  for (const a of def.approvalPolicies ?? []) for (const l of a.levels ?? []) need(strategies, l.assignmentStrategyId, 'assignment strategy', `approval '${a.id}'`);
  for (const s of def.assignmentStrategies ?? []) {
    for (const v of s.valueMap ?? []) need(strategies, v.strategyId, 'assignment strategy', `strategy '${s.id}'`);
    need(strategies, s.fallbackStrategyId, 'assignment strategy', `strategy '${s.id}'`);
  }
  return errs;
}

const dir = join(root, 'samples');
let failed = 0;
for (const f of readdirSync(dir).filter((x) => x.endsWith('.json'))) {
  const def = JSON.parse(readFileSync(join(dir, f), 'utf8'));
  const ok = validate(def);
  const errs = ok ? crossCheck(def) : (validate.errors ?? []).map((e) => `${e.instancePath} ${e.message}`);
  if (errs.length) { failed++; console.error(`✗ ${f}`); errs.forEach((e) => console.error(`   ${e}`)); }
  else console.log(`✓ ${f}`);
}
process.exit(failed ? 1 : 0);
