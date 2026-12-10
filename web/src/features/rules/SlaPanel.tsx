import { Button, Checkbox, Field, Input, makeStyles, mergeClasses, Select, Switch, Table, TableBody, TableCell, TableHeader, TableHeaderCell, TableRow, tokens } from '@fluentui/react-components';
import type { Step } from '@/generated/serviceDefinition';
import { t } from '@/shared/i18n';
import {
  addAction,
  addPolicyForStep,
  addTimer,
  addWarning,
  describeDuration,
  escalationChain,
  newEscalateAction,
  removeTimer,
  removeWarning,
  setBreachActions,
  setStepPolicy,
  slaPolicy,
  stepsUsingPolicy,
  updatePolicy,
  updateTimer,
  updateWarning,
  type EscalationRow,
} from './model';
import { ActionIdsEditor, DurationInput, IdSelect, Muted, RemoveButton, Section, useRules, useUiStyles , CheckGroup } from './ui';

const useStyles = makeStyles({
  bar: { display: 'flex', height: '28px', borderRadius: tokens.borderRadiusMedium, overflow: 'hidden', color: tokens.colorNeutralForegroundOnBrand, fontSize: tokens.fontSizeBase200, fontWeight: tokens.fontWeightSemibold },
  seg: { display: 'flex', alignItems: 'center', paddingInline: tokens.spacingHorizontalS, whiteSpace: 'nowrap', overflow: 'hidden' },
  ok: { background: tokens.colorPaletteGreenBackground3 },
  warn: { background: tokens.colorPaletteMarigoldBackground3 },
  bad: { background: tokens.colorPaletteRedBackground3, flexGrow: 1 },
  ticks: { display: 'flex', justifyContent: 'space-between', fontSize: tokens.fontSizeBase100, color: tokens.colorNeutralForeground3 },
  when: { minWidth: '220px', verticalAlign: 'top' },
});

export function SlaPanel({ step }: { step: Step }) {
  const { def, update, lang, L } = useRules();
  const s = useStyles();
  const ui = useUiStyles();
  const policy = slaPolicy(def, step.slaPolicyId);
  const shared = policy ? stepsUsingPolicy(def, policy.id).filter((x) => x.id !== step.id) : [];
  const firstWarn = policy?.warnings?.map((w) => w.atPercent).sort((a, b) => a - b)[0] ?? 100;
  const statuses = def.journey.statusModel ?? [];

  return (
    <>
      <Section title={`${L('slaPolicy')} · ${t(step.name, lang)}`}>
        <div className={ui.row}>
          <IdSelect
            label={L('slaPolicy')}
            className={ui.medium}
            value={step.slaPolicyId}
            emptyLabel={L('none')}
            options={(def.sla?.policies ?? []).map((p) => ({ id: p.id, text: `${p.name ?? p.id} · ${describeDuration(p.target)}` }))}
            onChange={(id) => update((d) => setStepPolicy(d, step.id, id))}
          />
          {!policy && (
            <Button appearance="primary" onClick={() => update((d) => addPolicyForStep(d, step.id))}>
              {L('addSla')}
            </Button>
          )}
        </div>
        {!policy && <Muted>{L('noStepSla')}</Muted>}
        {policy && (
          <>
            {shared.length > 0 && <Muted>{`${L('sharedPolicy')} ${shared.map((x) => t(x.name, lang)).join(', ')}`}</Muted>}
            <div className={ui.row}>
              <Field label={L('name')} className={ui.medium}>
                <Input value={policy.name ?? ''} onChange={(_, d) => update((x) => updatePolicy(x, policy.id, (p) => ({ ...p, name: d.value })))} />
              </Field>
              <DurationInput label={L('target')} value={policy.target} onChange={(iso) => update((x) => updatePolicy(x, policy.id, (p) => ({ ...p, target: iso })))} />
              <IdSelect
                label={L('calendar')}
                className={ui.medium}
                value={policy.calendarId}
                emptyLabel={L('calendar247')}
                options={(def.sla?.calendars ?? []).map((c) => ({ id: c.id, text: c.name ?? c.id }))}
                onChange={(id) => update((x) => updatePolicy(x, policy.id, (p) => ({ ...p, calendarId: id })))}
              />
            </div>
            {statuses.length > 0 && (
              <CheckGroup label={L('pauseOn')}>
                  {statuses.map((st) => (
                    <Checkbox
                      key={st.id}
                      label={t(st.label, lang)}
                      checked={policy.pauseOnStatuses?.includes(st.id) ?? false}
                      onChange={(_, d) =>
                        update((x) =>
                          updatePolicy(x, policy.id, (p) => ({
                            ...p,
                            pauseOnStatuses: d.checked ? [...(p.pauseOnStatuses ?? []), st.id] : (p.pauseOnStatuses ?? []).filter((id) => id !== st.id),
                          })),
                        )
                      }
                    />
                  ))}
              </CheckGroup>
            )}
            <div className={s.bar} aria-hidden>
              <div className={mergeClasses(s.seg, s.ok)} style={{ width: `${firstWarn / 1.5}%` }}>
                {L('onTrack')}
              </div>
              <div className={mergeClasses(s.seg, s.warn)} style={{ width: `${(100 - firstWarn) / 1.5}%` }}>
                {L('warning')}
              </div>
              <div className={mergeClasses(s.seg, s.bad)}>{L('breached')}</div>
            </div>
            <div className={s.ticks}>
              <span>0</span>
              <span>{describeDuration(policy.target)}</span>
              <span />
            </div>
          </>
        )}
      </Section>
      <EscalationChain step={step} />
    </>
  );
}

function EscalationChain({ step }: { step: Step }) {
  const { def, update, lang, L } = useRules();
  const s = useStyles();
  const ui = useUiStyles();
  const policy = slaPolicy(def, step.slaPolicyId);
  const rows = escalationChain(def, step);
  const strategies = def.assignmentStrategies ?? [];

  const newEscalation = (strategyId: string) =>
    update((d) => {
      const exists = (d.actions ?? []).some((a) => a.type === 'escalate' && a.params?.toStrategyId === strategyId);
      return exists ? d : addAction(d, newEscalateAction(d, strategyId)).def;
    });

  const whenCell = (r: EscalationRow) => {
    if (r.kind === 'warning' && policy)
      return (
        <Field label={L('atPercent')}>
          <Input
            type="number"
            min={1}
            max={99}
            value={String(r.atPercent ?? '')}
            onChange={(_, d) => update((x) => updateWarning(x, policy.id, Number(r.key), { atPercent: Number(d.value) || 1 }))}
          />
        </Field>
      );
    if (r.kind === 'breach') return <strong>{L('onBreach')}</strong>;
    return (
      <div className={ui.row}>
        <DurationInput label={L('after')} value={r.after} onChange={(iso) => update((x) => updateTimer(x, step.id, r.key, { after: iso }))} />
        <Switch label={L('leaveStep')} checked={r.interrupting ?? false} onChange={(_, d) => update((x) => updateTimer(x, step.id, r.key, { interrupting: d.checked }))} />
        {r.interrupting && (
          <IdSelect
            label={L('goTo')}
            value={r.targetStepId}
            emptyLabel="—"
            options={def.journey.steps.filter((x) => x.id !== step.id).map((x) => ({ id: x.id, text: t(x.name, lang) }))}
            onChange={(id) => update((x) => updateTimer(x, step.id, r.key, { targetStepId: id }))}
          />
        )}
      </div>
    );
  };

  const setIds = (r: EscalationRow, ids: string[]) =>
    update((x) => {
      if (r.kind === 'warning' && policy) return updateWarning(x, policy.id, Number(r.key), { actionIds: ids });
      if (r.kind === 'breach' && policy) return setBreachActions(x, policy.id, ids);
      return updateTimer(x, step.id, r.key, { actionIds: ids });
    });

  const remove = (r: EscalationRow) =>
    update((x) => {
      if (r.kind === 'warning' && policy) return removeWarning(x, policy.id, Number(r.key));
      if (r.kind === 'breach' && policy) return setBreachActions(x, policy.id, []);
      return removeTimer(x, step.id, r.key);
    });

  return (
    <Section
      title={L('chain')}
      actions={
        <>
          {policy && (
            <Button size="small" onClick={() => update((x) => addWarning(x, policy.id, 50))}>
              {L('addReminder')}
            </Button>
          )}
          <Button size="small" onClick={() => update((x) => addTimer(x, step.id, { after: 'P1D', calendarId: policy?.calendarId }))}>
            {L('addTimer')}
          </Button>
          <Select size="small" aria-label={L('newEscalation')} value="" onChange={(_, d) => d.value && newEscalation(d.value)}>
            <option value="">{L('newEscalation')}</option>
            {strategies.map((st) => (
              <option key={st.id} value={st.id}>
                {st.name ?? st.id}
              </option>
            ))}
          </Select>
        </>
      }
    >
      {!policy && <Muted>{L('needsSla')}</Muted>}
      {rows.length === 0 ? (
        <Muted>{L('emptyChain')}</Muted>
      ) : (
        <Table size="small" aria-label={L('chain')}>
          <TableHeader>
            <TableRow>
              <TableHeaderCell>{L('when')}</TableHeaderCell>
              <TableHeaderCell>{L('actions')}</TableHeaderCell>
              <TableHeaderCell style={{ width: '40px' }} />
            </TableRow>
          </TableHeader>
          <TableBody>
            {rows.map((r) => (
              <TableRow key={`${r.kind}-${r.key}`} data-kind={r.kind}>
                <TableCell className={s.when}>{whenCell(r)}</TableCell>
                <TableCell>
                  <ActionIdsEditor ids={r.actionIds} onChange={(ids) => setIds(r, ids)} />
                </TableCell>
                <TableCell>{(r.kind !== 'breach' || r.actionIds.length > 0) && <RemoveButton what={r.kind} onClick={() => remove(r)} />}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </Section>
  );
}
