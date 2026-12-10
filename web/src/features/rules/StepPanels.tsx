import { useState } from 'react';
import {
  Button,
  Checkbox,
  Field,
  Input,
  Radio,
  RadioGroup,
  Select,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
} from '@fluentui/react-components';
import type { NotifyChannel, PaymentConfig, PaymentMethod, Step } from '@/generated/serviceDefinition';
import { t } from '@/shared/i18n';
import {
  action,
  addAction,
  addStepNotification,
  newNotifyAction,
  removeStepNotification,
  roleAccess,
  setRoleAccess,
  stepNotifications,
  updateAction,
  updateStep,
  type Access,
  type NotificationTrigger,
} from './model';
import { channelLabel, methodLabel } from './strings';
import { DurationInput, IdSelect, LocalizedInput, Muted, RemoveButton, Section, useRules, useUiStyles , CheckGroup } from './ui';

// ---------------------------------------------------------------- notifications

const CHANNELS: NotifyChannel[] = ['email', 'sms', 'portal', 'teams', 'push'];

/** Edits one notify action: channels, recipients, template key and the en/ar subject and body. */
export function TemplateEditor({ actionId }: { actionId: string }) {
  const { def, update, lang, L } = useRules();
  const ui = useUiStyles();
  const a = action(def, actionId);
  if (!a) return <Muted>{`"${actionId}" (missing)`}</Muted>;
  const n = a.notify ?? {};
  const setN = (patch: Partial<typeof n>) => update((d) => updateAction(d, actionId, (x) => ({ ...x, notify: { ...x.notify, ...patch } })));
  return (
    <div role="group" aria-label={`${L('template')} ${a.name ?? a.id}`} style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
      <div className={ui.row}>
        <Field label={L('name')} className={ui.medium}>
          <Input value={a.name ?? ''} onChange={(_, d) => update((x) => updateAction(x, actionId, (y) => ({ ...y, name: d.value })))} />
        </Field>
        <Field label={L('templateKey')}>
          <Input value={n.templateId ?? ''} onChange={(_, d) => setN({ templateId: d.value || undefined })} />
        </Field>
        <Field label={L('recipients')} className={ui.grow} hint="applicant, assignee, team:<id>, role:<id>, user:<id>">
          <Input
            value={(n.recipients ?? []).join(', ')}
            onChange={(_, d) =>
              setN({
                recipients: d.value
                  .split(',')
                  .map((x) => x.trim())
                  .filter(Boolean),
              })
            }
          />
        </Field>
      </div>
      <CheckGroup label={L('channels')}>
          {CHANNELS.map((c) => (
            <Checkbox
              key={c}
              label={channelLabel(c, lang)}
              checked={n.channels?.includes(c) ?? false}
              onChange={(_, d) => setN({ channels: d.checked ? [...(n.channels ?? []), c] : (n.channels ?? []).filter((x) => x !== c) })}
            />
          ))}
      </CheckGroup>
      <LocalizedInput label={L('subject')} value={n.subject} onChange={(v) => setN({ subject: v })} />
      <LocalizedInput label={L('body')} value={n.body} onChange={(v) => setN({ body: v })} multiline />
      <Muted>{L('placeholders')}</Muted>
    </div>
  );
}

const parseTrigger = (k: string): NotificationTrigger => (k === 'enter' ? { on: 'enter' } : k === 'exit' ? { on: 'exit' } : { on: 'exit', outcomeId: k.slice('outcome:'.length) });

export function NotificationsPanel({ step }: { step: Step }) {
  const { def, update, lang, L } = useRules();
  const ui = useUiStyles();
  const [open, setOpen] = useState<string | undefined>();
  const [trigger, setTrigger] = useState('enter');
  const [template, setTemplate] = useState('');
  const rows = stepNotifications(def, step);
  const templates = (def.actions ?? []).filter((a) => a.type === 'notify');
  const outcomeText = (id: string) => t(step.outcomes?.find((o) => o.id === id)?.label, lang) || id;
  const triggerText = (tr: NotificationTrigger) => (tr.on === 'enter' ? L('stepEntered') : tr.outcomeId ? `${L('outcome')}: ${outcomeText(tr.outcomeId)}` : L('stepCompleted'));

  const add = () => {
    if (template) return update((d) => addStepNotification(d, step.id, template, parseTrigger(trigger)));
    // No template chosen: create one for this step and open it for editing.
    const preset = newNotifyAction('applicant', `${step.id}-${trigger.replace(':', '-')}`);
    const { id } = addAction(def, preset);
    update((d) => {
      const created = addAction(d, { ...preset, id });
      return addStepNotification(created.def, step.id, created.id, parseTrigger(trigger));
    });
    setOpen(id);
  };

  return (
    <Section title={L('notifTab')}>
      {rows.length === 0 ? (
        <Muted>{L('noNotifications')}</Muted>
      ) : (
        <Table size="small" aria-label={L('notifTab')}>
          <TableHeader>
            <TableRow>
              <TableHeaderCell>{L('trigger')}</TableHeaderCell>
              <TableHeaderCell>{L('template')}</TableHeaderCell>
              <TableHeaderCell>{L('channels')}</TableHeaderCell>
              <TableHeaderCell>{L('recipients')}</TableHeaderCell>
              <TableHeaderCell />
            </TableRow>
          </TableHeader>
          <TableBody>
            {rows.map((r) => {
              const a = action(def, r.actionId);
              return (
                <TableRow key={`${r.hook}-${r.index}`}>
                  <TableCell>{triggerText(r.trigger)}</TableCell>
                  <TableCell>
                    <Button appearance="transparent" size="small" onClick={() => setOpen(open === r.actionId ? undefined : r.actionId)}>
                      {a?.name ?? r.actionId}
                    </Button>
                  </TableCell>
                  <TableCell>{(a?.notify?.channels ?? []).map((c) => channelLabel(c, lang)).join(' + ')}</TableCell>
                  <TableCell>{(a?.notify?.recipients ?? []).join(', ')}</TableCell>
                  <TableCell>
                    <RemoveButton what={a?.name ?? r.actionId} onClick={() => update((d) => removeStepNotification(d, step.id, r.hook, r.index))} />
                  </TableCell>
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
      )}
      {open && <TemplateEditor actionId={open} />}
      <div className={ui.row}>
        <Field label={L('trigger')}>
          <Select value={trigger} onChange={(_, d) => setTrigger(d.value)}>
            <option value="enter">{L('stepEntered')}</option>
            <option value="exit">{L('stepCompleted')}</option>
            {(step.outcomes ?? []).map((o) => (
              <option key={o.id} value={`outcome:${o.id}`}>
                {`${L('outcome')}: ${t(o.label, lang)}`}
              </option>
            ))}
          </Select>
        </Field>
        <Field label={L('template')} className={ui.medium}>
          <Select value={template} onChange={(_, d) => setTemplate(d.value)}>
            <option value="">{L('newTemplate')}</option>
            {templates.map((a) => (
              <option key={a.id} value={a.id}>
                {a.name ?? a.notify?.templateId ?? a.id}
              </option>
            ))}
          </Select>
        </Field>
        <Button appearance="primary" onClick={add}>
          {L('addNotification')}
        </Button>
      </div>
    </Section>
  );
}

// ---------------------------------------------------------------- visibility

export function VisibilityPanel({ step }: { step: Step }) {
  const { def, update, lang, L } = useRules();
  const roles = def.org?.roles ?? [];
  return (
    <Section title={L('visTab')}>
      {roles.length === 0 ? (
        <Muted>{L('noRoles')}</Muted>
      ) : (
        <Table size="small" aria-label={L('visTab')}>
          <TableHeader>
            <TableRow>
              <TableHeaderCell>{L('role')}</TableHeaderCell>
              <TableHeaderCell>{`${L('hidden')} / ${L('read')} / ${L('edit')}`}</TableHeaderCell>
            </TableRow>
          </TableHeader>
          <TableBody>
            {roles.map((r) => (
              <TableRow key={r.id}>
                <TableCell>
                  {t(r.name, lang)} <Muted>{r.audience === 'external' ? '· portal' : ''}</Muted>
                </TableCell>
                <TableCell>
                  <RadioGroup
                    layout="horizontal"
                    aria-label={`${t(r.name, lang)} access`}
                    value={roleAccess(step, r.id)}
                    onChange={(_, d) => update((x) => setRoleAccess(x, step.id, r.id, d.value as Access))}
                  >
                    <Radio value="hidden" label={L('hidden')} />
                    <Radio value="read" label={L('read')} />
                    <Radio value="edit" label={L('edit')} />
                  </RadioGroup>
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
      <Muted>{L('visibilityHelp')}</Muted>
    </Section>
  );
}

// ---------------------------------------------------------------- payment

const METHODS: PaymentMethod[] = ['card', 'bankTransfer', 'wallet', 'cash', 'exemption'];

export function PaymentPanel({ step }: { step: Step }) {
  const { def, update, lang, L } = useRules();
  const ui = useUiStyles();
  if (step.type !== 'payment') return <Section title={L('payTab')}>{<Muted>{L('notPayment')}</Muted>}</Section>;
  const p: PaymentConfig = step.payment ?? { feeIds: [] };
  const set = (patch: Partial<PaymentConfig>) => update((d) => updateStep(d, step.id, (s) => ({ ...s, payment: { ...(s.payment ?? { feeIds: [] }), ...patch } })));
  const outcomes = (step.outcomes ?? []).map((o) => ({ id: o.id, text: t(o.label, lang) }));
  return (
    <Section title={L('payTab')}>
      <CheckGroup label={L('feesCharged')}>
          {(def.fees ?? []).map((f) => (
            <Checkbox
              key={f.id}
              label={`${t(f.name, lang)} · ${f.amountExpression ?? f.amount ?? ''} ${f.currency ?? ''}`}
              checked={p.feeIds.includes(f.id)}
              onChange={(_, d) => set({ feeIds: d.checked ? [...p.feeIds, f.id] : p.feeIds.filter((x) => x !== f.id) })}
            />
          ))}
      </CheckGroup>
      <div className={ui.row}>
        <Field label={L('gateway')}>
          <Input value={p.gateway ?? ''} placeholder="card-gateway" onChange={(_, d) => set({ gateway: d.value || undefined })} />
        </Field>
        <Field label={L('currency')} className={ui.narrow}>
          <Input value={p.currency ?? ''} maxLength={3} onChange={(_, d) => set({ currency: d.value.toUpperCase() || undefined })} />
        </Field>
        <DurationInput label={L('paymentWindow')} value={p.paymentWindow} onChange={(iso) => set({ paymentWindow: iso })} />
      </div>
      <CheckGroup label={L('methods')}>
          {METHODS.map((m) => (
            <Checkbox
              key={m}
              label={methodLabel(m, lang)}
              checked={p.methods?.includes(m) ?? false}
              onChange={(_, d) => set({ methods: d.checked ? [...(p.methods ?? []), m] : (p.methods ?? []).filter((x) => x !== m) })}
            />
          ))}
      </CheckGroup>
      <div className={ui.row}>
        <IdSelect label={L('successOutcome')} className={ui.medium} value={p.successOutcomeId} emptyLabel="—" options={outcomes} onChange={(v) => set({ successOutcomeId: v })} />
        <IdSelect label={L('failureOutcome')} className={ui.medium} value={p.failureOutcomeId} emptyLabel="—" options={outcomes} onChange={(v) => set({ failureOutcomeId: v })} />
      </div>
    </Section>
  );
}
