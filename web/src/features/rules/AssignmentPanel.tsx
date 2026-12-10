import { useState } from 'react';
import { Button, Checkbox, Field, Input, Select, Table, TableBody, TableCell, TableHeader, TableHeaderCell, TableRow, Textarea } from '@fluentui/react-components';
import type { ApprovalMode, AssignmentType, QuorumType, RejectRule, Step } from '@/generated/serviceDefinition';
import { t } from '@/shared/i18n';
import {
  addStrategyForStep,
  ASSIGNMENT_TYPES,
  describeDuration,
  describeStrategy,
  setStrategyType,
  strategy as findStrategy,
  uniqueId,
  updateApproval,
  updateStep,
  updateStrategy,
} from './model';
import { assignmentLabel } from './strings';
import { IdSelect, LocalizedInput, Muted, RemoveButton, Section, useRules, useUiStyles } from './ui';

export function AssignmentPanel({ step }: { step: Step }) {
  const { def, update, L } = useRules();
  const ui = useUiStyles();
  const strategies = def.assignmentStrategies ?? [];
  return (
    <>
      {step.type === 'approval' && <ApprovalEditor step={step} />}
      {step.type !== 'approval' && (
        <Section title={L('strategy')}>
          <div className={ui.row}>
            <IdSelect
              label={L('strategy')}
              className={ui.medium}
              value={step.assignmentStrategyId}
              emptyLabel={L('none')}
              options={strategies.map((s) => ({ id: s.id, text: s.name ?? s.id }))}
              onChange={(id) => update((d) => updateStep(d, step.id, (s) => ({ ...s, assignmentStrategyId: id })))}
            />
            <Button onClick={() => update((d) => addStrategyForStep(d, step.id))}>{L('newStrategy')}</Button>
          </div>
          {step.assignmentStrategyId && <StrategyEditor id={step.assignmentStrategyId} />}
        </Section>
      )}
    </>
  );
}

/** Edits one assignment strategy in place. Fields shown depend on the strategy type. */
export function StrategyEditor({ id }: { id: string }) {
  const { def, update, lang, L } = useRules();
  const ui = useUiStyles();
  const s = findStrategy(def, id);
  if (!s) return <Muted>{`"${id}" (missing)`}</Muted>;
  const set = (patch: Partial<typeof s>) => update((d) => updateStrategy(d, id, (x) => ({ ...x, ...patch })));
  const users = (def.org?.users ?? []).map((u) => ({ id: u.id, text: u.title ? `${u.name} · ${u.title}` : u.name }));
  const teams = (def.org?.teams ?? []).map((tm) => ({ id: tm.id, text: tm.name }));
  const roles = (def.org?.roles ?? []).map((r) => ({ id: r.id, text: t(r.name, lang) }));
  const others = (def.assignmentStrategies ?? []).filter((x) => x.id !== id).map((x) => ({ id: x.id, text: x.name ?? x.id }));
  const usedBy = def.journey.steps.filter((st) => st.assignmentStrategyId === id);

  return (
    <div role="group" aria-label={`${L('strategy')} ${s.name ?? s.id}`} style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
      <Muted>{describeStrategy(def, s)}</Muted>
      {usedBy.length > 1 && <Muted>{`${L('sharedStrategy')} ${usedBy.map((st) => t(st.name, lang)).join(', ')}`}</Muted>}
      <div className={ui.row}>
        <Field label={L('name')} className={ui.medium}>
          <Input value={s.name ?? ''} onChange={(_, d) => set({ name: d.value })} />
        </Field>
        <Field label={L('type')} className={ui.medium}>
          <Select value={s.type} onChange={(_, d) => update((x) => setStrategyType(x, id, d.value as AssignmentType))}>
            {ASSIGNMENT_TYPES.map((ty) => (
              <option key={ty} value={ty}>
                {assignmentLabel(ty, lang)}
              </option>
            ))}
          </Select>
        </Field>
        {s.type === 'specificUser' && <IdSelect label={L('user')} className={ui.medium} value={s.userId} emptyLabel="—" options={users} onChange={(v) => set({ userId: v })} />}
        {(s.type === 'teamQueue' || s.type === 'roundRobin' || s.type === 'leastLoaded') && (
          <IdSelect label={L('team')} className={ui.medium} value={s.teamId} emptyLabel="—" options={teams} onChange={(v) => set({ teamId: v })} />
        )}
        {(s.type === 'roundRobin' || s.type === 'leastLoaded') && <IdSelect label={L('role')} className={ui.medium} value={s.roleId} emptyLabel="—" options={roles} onChange={(v) => set({ roleId: v })} />}
        {s.type === 'teamQueue' && (
          <>
            <Field label={L('queue')}>
              <Input value={s.queue ?? ''} onChange={(_, d) => set({ queue: d.value })} />
            </Field>
            <Field label={L('claimMode')}>
              <Select value={s.claimMode ?? 'direct'} onChange={(_, d) => set({ claimMode: d.value as 'direct' | 'claim' })}>
                <option value="direct">{L('direct')}</option>
                <option value="claim">{L('claim')}</option>
              </Select>
            </Field>
          </>
        )}
        {s.type === 'byFieldValue' && (
          <Field label={L('field')} className={ui.medium}>
            <Input value={s.field ?? ''} placeholder="form.applicant.region" onChange={(_, d) => set({ field: d.value })} />
          </Field>
        )}
        {s.type === 'previousAssignee' && (
          <IdSelect
            label={L('previousStep')}
            className={ui.medium}
            value={s.previousStepId}
            emptyLabel="—"
            options={def.journey.steps.map((st) => ({ id: st.id, text: t(st.name, lang) }))}
            onChange={(v) => set({ previousStepId: v })}
          />
        )}
      </div>
      {s.type === 'expression' && (
        <Field label={L('formula')}>
          <Textarea value={s.expression ?? ''} placeholder="case.feeAmount > 5000 ? 'uKhalid' : 'team:teamLicensingManagers'" onChange={(_, d) => set({ expression: d.value })} />
        </Field>
      )}
      {s.type === 'byFieldValue' && (
        <Table size="small" aria-label={L('field')}>
          <TableHeader>
            <TableRow>
              <TableHeaderCell>{L('value')}</TableHeaderCell>
              <TableHeaderCell>{L('then')}</TableHeaderCell>
              <TableHeaderCell>{L('default')}</TableHeaderCell>
              <TableHeaderCell />
            </TableRow>
          </TableHeader>
          <TableBody>
            {(s.valueMap ?? []).map((row, i) => (
              <TableRow key={i}>
                <TableCell>
                  <Input
                    aria-label={L('value')}
                    disabled={row.isDefault}
                    value={row.isDefault ? '' : String(row.value ?? '')}
                    onChange={(_, d) => set({ valueMap: (s.valueMap ?? []).map((r, j) => (j === i ? { ...r, value: d.value } : r)) })}
                  />
                </TableCell>
                <TableCell>
                  <Select
                    aria-label={L('then')}
                    value={row.strategyId}
                    onChange={(_, d) => set({ valueMap: (s.valueMap ?? []).map((r, j) => (j === i ? { ...r, strategyId: d.value } : r)) })}
                  >
                    {others.map((o) => (
                      <option key={o.id} value={o.id}>
                        {o.text}
                      </option>
                    ))}
                  </Select>
                </TableCell>
                <TableCell>
                  <Checkbox
                    aria-label={L('default')}
                    checked={row.isDefault ?? false}
                    onChange={(_, d) =>
                      set({
                        valueMap: (s.valueMap ?? []).map((r, j) => {
                          if (j !== i) return d.checked ? { ...r, isDefault: undefined } : r;
                          const { value: _v, ...rest } = r;
                          return d.checked ? { ...rest, isDefault: true } : { ...r, isDefault: undefined };
                        }),
                      })
                    }
                  />
                </TableCell>
                <TableCell>
                  <RemoveButton what={String(row.value ?? L('default'))} onClick={() => set({ valueMap: (s.valueMap ?? []).filter((_, j) => j !== i) })} />
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
      {s.type === 'byFieldValue' && others[0] && (
        <div>
          <Button size="small" onClick={() => set({ valueMap: [...(s.valueMap ?? []), { value: '', strategyId: others[0]!.id }] })}>
            {L('addRow')}
          </Button>
        </div>
      )}
      <div className={ui.row}>
        <IdSelect label={L('fallback')} className={ui.medium} value={s.fallbackStrategyId} emptyLabel={L('none')} options={others} onChange={(v) => set({ fallbackStrategyId: v })} />
        <Checkbox label={L('allowReassign')} checked={s.allowReassign ?? false} onChange={(_, d) => set({ allowReassign: d.checked === true || undefined })} />
        <Checkbox label={L('useOoo')} checked={s.useOutOfOfficeDelegates ?? false} onChange={(_, d) => set({ useOutOfOfficeDelegates: d.checked === true || undefined })} />
      </div>
    </div>
  );
}

const MODES: ApprovalMode[] = ['single', 'sequential', 'parallel', 'committee'];
const QUORUMS: QuorumType[] = ['count', 'percent', 'all', 'majority'];
const REJECTS: RejectRule[] = ['anyReject', 'quorumReject', 'majorityReject'];

function ApprovalEditor({ step }: { step: Step }) {
  const { def, update, lang, L } = useRules();
  const ui = useUiStyles();
  const [open, setOpen] = useState<string | undefined>();
  const policy = def.approvalPolicies?.find((p) => p.id === step.approvalPolicyId);
  const strategies = (def.assignmentStrategies ?? []).map((s) => ({ id: s.id, text: s.name ?? s.id }));
  const slas = (def.sla?.policies ?? []).map((p) => ({ id: p.id, text: `${p.name ?? p.id} · ${describeDuration(p.target)}` }));
  const set = (fn: Parameters<typeof updateApproval>[2]) => policy && update((d) => updateApproval(d, policy.id, fn));

  return (
    <Section title={L('approvalPolicy')}>
      <IdSelect
        label={L('approvalPolicy')}
        className={ui.medium}
        value={step.approvalPolicyId}
        emptyLabel={L('none')}
        options={(def.approvalPolicies ?? []).map((p) => ({ id: p.id, text: p.name ?? p.id }))}
        onChange={(id) => update((d) => updateStep(d, step.id, (s) => ({ ...s, approvalPolicyId: id })))}
      />
      {policy && (
        <>
          <div className={ui.row}>
            <Field label={L('mode')}>
              <Select value={policy.mode} onChange={(_, d) => set((p) => ({ ...p, mode: d.value as ApprovalMode }))}>
                {MODES.map((m) => (
                  <option key={m} value={m}>
                    {m}
                  </option>
                ))}
              </Select>
            </Field>
            <Checkbox label={L('allowDelegation')} checked={policy.allowDelegation ?? false} onChange={(_, d) => set((p) => ({ ...p, allowDelegation: d.checked === true || undefined }))} />
            <Checkbox label={L('commentOnReject')} checked={policy.requireCommentOnReject ?? false} onChange={(_, d) => set((p) => ({ ...p, requireCommentOnReject: d.checked === true || undefined }))} />
          </div>
          {policy.mode === 'committee' ? (
            <div className={ui.row}>
              <IdSelect
                label={L('team')}
                className={ui.medium}
                value={policy.committee?.teamId}
                emptyLabel="—"
                options={(def.org?.teams ?? []).map((tm) => ({ id: tm.id, text: tm.name }))}
                onChange={(v) => set((p) => ({ ...p, committee: { ...p.committee, teamId: v } }))}
              />
              <Field label={L('quorum')}>
                <Select value={policy.committee?.quorumType ?? 'majority'} onChange={(_, d) => set((p) => ({ ...p, committee: { ...p.committee, quorumType: d.value as QuorumType } }))}>
                  {QUORUMS.map((q) => (
                    <option key={q} value={q}>
                      {q}
                    </option>
                  ))}
                </Select>
              </Field>
              {(policy.committee?.quorumType === 'count' || policy.committee?.quorumType === 'percent') && (
                <Field label={L('value')} className={ui.narrow}>
                  <Input type="number" min={1} value={String(policy.committee?.quorumValue ?? '')} onChange={(_, d) => set((p) => ({ ...p, committee: { ...p.committee, quorumValue: Number(d.value) || undefined } }))} />
                </Field>
              )}
              <Field label={L('rejectRule')}>
                <Select value={policy.committee?.rejectRule ?? 'anyReject'} onChange={(_, d) => set((p) => ({ ...p, committee: { ...p.committee, rejectRule: d.value as RejectRule } }))}>
                  {REJECTS.map((r) => (
                    <option key={r} value={r}>
                      {r}
                    </option>
                  ))}
                </Select>
              </Field>
              <IdSelect
                label={L('chair')}
                className={ui.medium}
                value={policy.committee?.chairUserId}
                emptyLabel="—"
                options={(def.org?.users ?? []).map((u) => ({ id: u.id, text: u.name }))}
                onChange={(v) => set((p) => ({ ...p, committee: { ...p.committee, chairUserId: v } }))}
              />
            </div>
          ) : (
            <>
              <Table size="small" aria-label={L('levels')}>
                <TableHeader>
                  <TableRow>
                    <TableHeaderCell>#</TableHeaderCell>
                    <TableHeaderCell>{L('name')}</TableHeaderCell>
                    <TableHeaderCell>{L('strategy')}</TableHeaderCell>
                    <TableHeaderCell>{L('slaPolicy')}</TableHeaderCell>
                    <TableHeaderCell>{L('onlyWhen')}</TableHeaderCell>
                    <TableHeaderCell />
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {(policy.levels ?? []).map((lv, i) => (
                    <TableRow key={lv.id}>
                      <TableCell>{i + 1}</TableCell>
                      <TableCell>{t(lv.name, lang) || lv.id}</TableCell>
                      <TableCell>
                        <Select
                          aria-label={`${L('strategy')} ${i + 1}`}
                          style={{ minWidth: 200 }}
                          value={lv.assignmentStrategyId}
                          onChange={(_, d) => set((p) => ({ ...p, levels: (p.levels ?? []).map((x) => (x.id === lv.id ? { ...x, assignmentStrategyId: d.value } : x)) }))}
                        >
                          {strategies.map((o) => (
                            <option key={o.id} value={o.id}>
                              {o.text}
                            </option>
                          ))}
                        </Select>{' '}
                        <Button size="small" appearance="transparent" onClick={() => setOpen(open === lv.id ? undefined : lv.id)}>
                          {L('edit')}
                        </Button>
                      </TableCell>
                      <TableCell>
                        <Select
                          aria-label={`${L('slaPolicy')} ${i + 1}`}
                          value={lv.slaPolicyId ?? ''}
                          onChange={(_, d) => set((p) => ({ ...p, levels: (p.levels ?? []).map((x) => (x.id === lv.id ? { ...x, slaPolicyId: d.value || undefined } : x)) }))}
                        >
                          <option value="">{L('none')}</option>
                          {slas.map((o) => (
                            <option key={o.id} value={o.id}>
                              {o.text}
                            </option>
                          ))}
                        </Select>
                      </TableCell>
                      <TableCell>
                        <Muted>{lv.when ? (lv.when.op === 'compare' ? `${lv.when.left} ${lv.when.operator} ${JSON.stringify(lv.when.right)}` : lv.when.expression ?? lv.when.description ?? lv.when.op) : '—'}</Muted>
                      </TableCell>
                      <TableCell>
                        <RemoveButton what={t(lv.name, lang) || lv.id} onClick={() => set((p) => ({ ...p, levels: (p.levels ?? []).filter((x) => x.id !== lv.id) }))} />
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
              {open && policy.levels?.find((l) => l.id === open) && (
                <>
                  <LocalizedInput
                    label={L('name')}
                    value={policy.levels.find((l) => l.id === open)!.name}
                    onChange={(v) => set((p) => ({ ...p, levels: (p.levels ?? []).map((x) => (x.id === open ? { ...x, name: v } : x)) }))}
                  />
                  <StrategyEditor id={policy.levels.find((l) => l.id === open)!.assignmentStrategyId} />
                </>
              )}
              {strategies[0] && (
                <div>
                  <Button
                    size="small"
                    onClick={() =>
                      set((p) => {
                        const id = uniqueId(`l${(p.levels?.length ?? 0) + 1}`, (p.levels ?? []).map((l) => l.id));
                        return { ...p, levels: [...(p.levels ?? []), { id, name: { en: `Level ${(p.levels?.length ?? 0) + 1}`, ar: `المستوى ${(p.levels?.length ?? 0) + 1}` }, assignmentStrategyId: strategies[0]!.id }] };
                      })
                    }
                  >
                    {L('addLevel')}
                  </Button>
                </div>
              )}
            </>
          )}
        </>
      )}
    </Section>
  );
}
