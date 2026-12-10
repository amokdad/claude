import { useState } from 'react';
import {
  Button,
  Checkbox,
  Field,
  Input,
  Select,
  Switch,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
} from '@fluentui/react-components';
import type { Condition, ConditionOperator, WorkingDay } from '@/generated/serviceDefinition';
import { t } from '@/shared/i18n';
import {
  actionUsage,
  addAction,
  addCalendar,
  addFee,
  asDate,
  calendarUsage,
  dateText,
  describeDuration,
  effectiveAssignee,
  evaluateFees,
  feeInputs,
  hoursPerDay,
  newNotifyAction,
  removeCalendar,
  removeFee,
  updateCalendar,
  updateFee,
  updateStrategy,
  updateUserOutOfOffice,
} from './model';
import { dayLabel } from './strings';
import { TemplateEditor } from './StepPanels';
import { IdSelect, LocalizedInput, Muted, RemoveButton, Section, useRules, useUiStyles , CheckGroup } from './ui';

const WEEK: WorkingDay[] = ['mon', 'tue', 'wed', 'thu', 'fri', 'sat', 'sun'];

// ---------------------------------------------------------------- calendars

export function CalendarsPanel() {
  const { def, update, lang, L } = useRules();
  const ui = useUiStyles();
  const calendars = def.sla?.calendars ?? [];
  return (
    <>
      <Section title={L('caseSla')}>
        <IdSelect
          label={L('caseSla')}
          className={ui.medium}
          value={def.sla?.serviceSlaPolicyId}
          emptyLabel={L('none')}
          options={(def.sla?.policies ?? []).map((p) => ({ id: p.id, text: `${p.name ?? p.id} · ${describeDuration(p.target)}` }))}
          onChange={(id) => update((d) => ({ ...d, sla: { ...d.sla, serviceSlaPolicyId: id } }))}
        />
      </Section>
      {calendars.map((c) => {
        const used = calendarUsage(def, c.id);
        const set = (fn: (x: typeof c) => typeof c) => update((d) => updateCalendar(d, c.id, fn));
        return (
          <Section
            key={c.id}
            title={c.name ?? c.id}
            actions={
              <>
                <Muted>{`${L('usedIn')} ${used} ${L('rulesCount')} · ${hoursPerDay(c)} ${L('hoursPerDay')}`}</Muted>
                <Button size="small" disabled={used > 0} onClick={() => update((d) => removeCalendar(d, c.id))}>
                  {L('remove')}
                </Button>
              </>
            }
          >
            <div className={ui.row}>
              <Field label={L('name')} className={ui.medium}>
                <Input value={c.name ?? ''} onChange={(_, d) => set((x) => ({ ...x, name: d.value }))} />
              </Field>
              <Field label={L('timeZone')} className={ui.medium}>
                <Input value={c.timeZone} placeholder="Asia/Dubai" onChange={(_, d) => set((x) => ({ ...x, timeZone: d.value }))} />
              </Field>
              <Field label={L('start')}>
                <Input type="time" value={c.workingHours?.start ?? ''} onChange={(_, d) => set((x) => ({ ...x, workingHours: { start: d.value, end: x.workingHours?.end ?? '17:00' } }))} />
              </Field>
              <Field label={L('end')}>
                <Input type="time" value={c.workingHours?.end ?? ''} onChange={(_, d) => set((x) => ({ ...x, workingHours: { start: x.workingHours?.start ?? '08:00', end: d.value } }))} />
              </Field>
            </div>
            <CheckGroup label={L('workingDays')}>
                {WEEK.map((day) => (
                  <Checkbox
                    key={day}
                    label={dayLabel(day, lang)}
                    checked={c.workingDays.includes(day)}
                    onChange={(_, d) => set((x) => ({ ...x, workingDays: d.checked ? WEEK.filter((w) => w === day || x.workingDays.includes(w)) : x.workingDays.filter((w) => w !== day) }))}
                  />
                ))}
            </CheckGroup>
            <Table size="small" aria-label={`${L('holidays')} ${c.name ?? c.id}`}>
              <TableHeader>
                <TableRow>
                  <TableHeaderCell>{L('date')}</TableHeaderCell>
                  <TableHeaderCell>{L('name')}</TableHeaderCell>
                  <TableHeaderCell />
                </TableRow>
              </TableHeader>
              <TableBody>
                {(c.holidays ?? []).map((h, i) => (
                  <TableRow key={i}>
                    <TableCell>
                      <Input
                        type="date"
                        aria-label={L('date')}
                        value={dateText(h.date)}
                        onChange={(_, d) => set((x) => ({ ...x, holidays: (x.holidays ?? []).map((y, j) => (j === i ? { ...y, date: asDate(d.value) } : y)) }))}
                      />
                    </TableCell>
                    <TableCell>
                      <Input aria-label={L('name')} value={h.name ?? ''} onChange={(_, d) => set((x) => ({ ...x, holidays: (x.holidays ?? []).map((y, j) => (j === i ? { ...y, name: d.value } : y)) }))} />
                    </TableCell>
                    <TableCell>
                      <RemoveButton what={h.name ?? dateText(h.date)} onClick={() => set((x) => ({ ...x, holidays: (x.holidays ?? []).filter((_, j) => j !== i) }))} />
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
            <div>
              <Button size="small" onClick={() => set((x) => ({ ...x, holidays: [...(x.holidays ?? []), { date: asDate(new Date().toISOString().slice(0, 10)), name: '' }] }))}>
                {L('addHoliday')}
              </Button>
            </div>
          </Section>
        );
      })}
      <div>
        <Button onClick={() => update(addCalendar)}>{L('addCalendar')}</Button>
      </div>
    </>
  );
}

// ---------------------------------------------------------------- fees

const OPERATORS: ConditionOperator[] = ['eq', 'ne', 'gt', 'ge', 'lt', 'le', 'in', 'notIn', 'contains', 'isEmpty', 'isNotEmpty'];

const parseValue = (v: string): unknown => (v.trim() !== '' && !Number.isNaN(Number(v)) ? Number(v) : v);

/** Single "field operator value" condition. Nested groups are shown read-only. */
function SimpleCondition({ value, onChange }: { value: Condition | undefined; onChange: (c: Condition | undefined) => void }) {
  const { L } = useRules();
  const ui = useUiStyles();
  if (!value)
    return (
      <div className={ui.row}>
        <Muted>{L('alwaysApplies')}</Muted>
        <Button size="small" onClick={() => onChange({ op: 'compare', left: '', operator: 'eq', right: '' })}>
          {L('onlyWhen')}…
        </Button>
      </div>
    );
  if (value.op !== 'compare')
    return (
      <div className={ui.row}>
        <Muted>{value.expression ?? value.description ?? JSON.stringify(value)}</Muted>
        <RemoveButton what={L('onlyWhen')} onClick={() => onChange(undefined)} />
      </div>
    );
  const right = Array.isArray(value.right) ? value.right.join(', ') : value.right === undefined ? '' : String(value.right);
  return (
    <div className={ui.row}>
      <Field label={L('onlyWhen')} className={ui.medium}>
        <Input value={value.left ?? ''} placeholder="form.activity.riskLevel" onChange={(_, d) => onChange({ ...value, left: d.value })} />
      </Field>
      <Field label="op">
        <Select value={value.operator ?? 'eq'} onChange={(_, d) => onChange({ ...value, operator: d.value as ConditionOperator })}>
          {OPERATORS.map((o) => (
            <option key={o} value={o}>
              {o}
            </option>
          ))}
        </Select>
      </Field>
      {value.operator !== 'isEmpty' && value.operator !== 'isNotEmpty' && (
        <Field label={L('value')}>
          <Input
            value={right}
            onChange={(_, d) =>
              onChange({ ...value, right: value.operator === 'in' || value.operator === 'notIn' ? d.value.split(',').map((x) => parseValue(x.trim())) : parseValue(d.value) })
            }
          />
        </Field>
      )}
      <RemoveButton what={L('onlyWhen')} onClick={() => onChange(undefined)} />
    </div>
  );
}

export function FeesPanel() {
  const { def, update, lang, L } = useRules();
  const ui = useUiStyles();
  const fees = def.fees ?? [];
  const [sample, setSample] = useState<Record<string, string>>({});
  const inputs = feeInputs(fees);
  const results = evaluateFees(fees, sample);
  const total = results.reduce((n, r) => n + (r.applies && r.amount !== undefined ? r.amount + r.vat : 0), 0);

  return (
    <>
      {fees.map((f) => {
        const set = (fn: (x: typeof f) => typeof f) => update((d) => updateFee(d, f.id, fn));
        return (
          <Section key={f.id} title={t(f.name, lang)} actions={<RemoveButton what={t(f.name, lang)} onClick={() => update((d) => removeFee(d, f.id))} />}>
            <LocalizedInput label={L('name')} value={f.name} onChange={(v) => set((x) => ({ ...x, name: v }))} />
            <div className={ui.row}>
              <Field label={L('amount')} className={ui.narrow}>
                <Input type="number" min={0} value={f.amount === undefined ? '' : String(f.amount)} onChange={(_, d) => set((x) => ({ ...x, amount: d.value === '' ? undefined : Number(d.value) }))} />
              </Field>
              <Field label={L('amountExpression')} className={ui.grow}>
                <Input value={f.amountExpression ?? ''} placeholder="form.renewalPeriodYears * 1500" onChange={(_, d) => set((x) => ({ ...x, amountExpression: d.value || undefined }))} />
              </Field>
              <Field label={L('currency')} className={ui.narrow}>
                <Input value={f.currency ?? ''} maxLength={3} onChange={(_, d) => set((x) => ({ ...x, currency: d.value.toUpperCase() || undefined }))} />
              </Field>
              <Field label={L('vat')} className={ui.narrow}>
                <Input type="number" min={0} max={100} value={f.vatPercent === undefined ? '' : String(f.vatPercent)} onChange={(_, d) => set((x) => ({ ...x, vatPercent: d.value === '' ? undefined : Number(d.value) }))} />
              </Field>
              <Field label={L('glCode')} className={ui.narrow}>
                <Input value={f.glCode ?? ''} onChange={(_, d) => set((x) => ({ ...x, glCode: d.value || undefined }))} />
              </Field>
            </div>
            <SimpleCondition value={f.when} onChange={(c) => set((x) => ({ ...x, when: c }))} />
          </Section>
        );
      })}
      <div>
        <Button onClick={() => update(addFee)}>{L('addFee')}</Button>
      </div>
      {fees.length > 0 && (
        <Section title={L('tryIt')}>
          <div className={ui.row}>
            {inputs.map((p) => (
              <Field key={p} label={p}>
                <Input value={sample[p] ?? ''} onChange={(_, d) => setSample((s) => ({ ...s, [p]: d.value }))} />
              </Field>
            ))}
          </div>
          <Table size="small" aria-label={L('tryIt')}>
            <TableBody>
              {results.map((r) => {
                const f = fees.find((x) => x.id === r.id)!;
                return (
                  <TableRow key={r.id}>
                    <TableCell>{t(f.name, lang)}</TableCell>
                    <TableCell>{r.applies ? L('applies') : L('skipped')}</TableCell>
                    <TableCell>{r.amount === undefined ? '?' : `${(r.amount + r.vat).toLocaleString(lang === 'ar' ? 'ar-AE' : 'en-US')} ${f.currency ?? ''}`}</TableCell>
                  </TableRow>
                );
              })}
              <TableRow>
                <TableCell>
                  <strong>{L('total')}</strong>
                </TableCell>
                <TableCell />
                <TableCell>
                  <strong data-testid="fee-total">{total.toLocaleString(lang === 'ar' ? 'ar-AE' : 'en-US')}</strong>
                </TableCell>
              </TableRow>
            </TableBody>
          </Table>
        </Section>
      )}
    </>
  );
}

// ---------------------------------------------------------------- notification templates

export function TemplatesPanel() {
  const { def, update, L } = useRules();
  const templates = (def.actions ?? []).filter((a) => a.type === 'notify');
  return (
    <>
      {templates.map((a) => {
        const used = actionUsage(def, a.id);
        return (
          <Section key={a.id} title={a.name ?? a.notify?.templateId ?? a.id} actions={<Muted>{used.length ? `${L('usedBy')} ${used.join(', ')}` : L('unused')}</Muted>}>
            <TemplateEditor actionId={a.id} />
          </Section>
        );
      })}
      <div>
        <Button onClick={() => update((d) => addAction(d, newNotifyAction('applicant', 'new-template')).def)}>{L('newTemplate')}</Button>
      </div>
    </>
  );
}

// ---------------------------------------------------------------- delegation / out of office

export function DelegationPanel({ today = new Date().toISOString().slice(0, 10) }: { today?: string }) {
  const { def, update, L } = useRules();
  const ui = useUiStyles();
  const users = def.org?.users ?? [];
  const name = (id: string) => users.find((u) => u.id === id)?.name ?? id;
  const strategies = (def.assignmentStrategies ?? []).filter((s) => !['system', 'submitter'].includes(s.type));
  return (
    <>
      <Section title={L('outOfOffice')}>
        <Muted>{L('delegationHelp')}</Muted>
        {users.length === 0 ? (
          <Muted>{L('noUsers')}</Muted>
        ) : (
          <Table size="small" aria-label={L('outOfOffice')}>
            <TableHeader>
              <TableRow>
                <TableHeaderCell>{L('user')}</TableHeaderCell>
                <TableHeaderCell>{L('outOfOffice')}</TableHeaderCell>
                <TableHeaderCell>{L('from')}</TableHeaderCell>
                <TableHeaderCell>{L('until')}</TableHeaderCell>
                <TableHeaderCell>{L('delegateTo')}</TableHeaderCell>
                <TableHeaderCell>{L('todayGoesTo')}</TableHeaderCell>
              </TableRow>
            </TableHeader>
            <TableBody>
              {users.map((u) => {
                const o = u.outOfOffice;
                const away = !!o;
                const eff = effectiveAssignee(def, u.id, today);
                return (
                  <TableRow key={u.id}>
                    <TableCell>
                      <strong>{u.name}</strong> <Muted>{u.title ?? ''}</Muted>
                    </TableCell>
                    <TableCell>
                      <Switch
                        aria-label={`${L('outOfOffice')} ${u.name}`}
                        label={away ? L('outOfOffice') : L('available')}
                        checked={away}
                        onChange={(_, d) => update((x) => updateUserOutOfOffice(x, u.id, d.checked ? { from: asDate(today) } : undefined))}
                      />
                    </TableCell>
                    <TableCell>
                      {away && <Input type="date" aria-label={`${L('from')} ${u.name}`} value={dateText(o.from)} onChange={(_, d) => update((x) => updateUserOutOfOffice(x, u.id, { ...o, from: d.value ? asDate(d.value) : undefined }))} />}
                    </TableCell>
                    <TableCell>
                      {away && <Input type="date" aria-label={`${L('until')} ${u.name}`} value={dateText(o.until)} onChange={(_, d) => update((x) => updateUserOutOfOffice(x, u.id, { ...o, until: d.value ? asDate(d.value) : undefined }))} />}
                    </TableCell>
                    <TableCell>
                      {away && (
                        <Select aria-label={`${L('delegateTo')} ${u.name}`} value={o.delegateUserId ?? ''} onChange={(_, d) => update((x) => updateUserOutOfOffice(x, u.id, { ...o, delegateUserId: d.value || undefined }))}>
                          <option value="">—</option>
                          {users
                            .filter((x) => x.id !== u.id)
                            .map((x) => (
                              <option key={x.id} value={x.id}>
                                {x.name}
                              </option>
                            ))}
                        </Select>
                      )}
                    </TableCell>
                    <TableCell>{eff.via.length ? name(eff.userId) : '—'}</TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        )}
      </Section>
      <Section title={L('useOoo')}>
        <div className={ui.row}>
          {strategies.map((s) => (
            <Checkbox
              key={s.id}
              label={s.name ?? s.id}
              checked={s.useOutOfOfficeDelegates ?? false}
              onChange={(_, d) => update((x) => updateStrategy(x, s.id, (y) => ({ ...y, useOutOfOfficeDelegates: d.checked === true || undefined })))}
            />
          ))}
        </div>
      </Section>
    </>
  );
}
