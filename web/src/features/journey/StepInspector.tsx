import { useEffect, useState } from 'react';
import { Badge, Button, Checkbox, Field, Input, Link, Select, Switch, Text } from '@fluentui/react-components';
import { AddRegular, DeleteRegular, FlagRegular, OpenRegular } from '@fluentui/react-icons';
import type { JoinMode, OutcomeStyle, ServiceDefinition, Step, StepType } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import { ActionsEditor } from './ActionsEditor';
import { ApprovalEditor } from './ApprovalEditor';
import type { FieldRef } from './conditions';
import { LocalizedInput, NumberField, PickField, Section, TextField, useInspectorStyles } from './controls';
import { L } from './labels';
import {
  addOutcome,
  CHANNELS,
  deleteOutcome,
  deleteSteps,
  isGateway,
  renameStepId,
  routeOutcome,
  setStartStep,
  STEP_TYPES,
  updateOutcome,
  updateStep,
} from './model';
import { IssueList } from './IssueList';
import type { JourneyIssue } from './validate';

interface Props {
  def: ServiceDefinition;
  step: Step;
  update: (fn: (d: ServiceDefinition) => ServiceDefinition) => void;
  catalog: FieldRef[];
  lang: Lang;
  issues: JourneyIssue[];
  onSelectTransition: (id: string) => void;
  onRenamed: (id: string) => void;
  onDeleted: () => void;
  /** Opens the case status editor (optionally focused on one status). */
  onManageStatuses?: (statusId?: string) => void;
  /** Opens the sub-process list, or one sub-process's flow when an id is given. */
  onManageSubProcesses?: (openId?: string) => void;
}

export function StepInspector({ def, step, update, catalog, lang, issues, onSelectTransition, onRenamed, onDeleted, onManageStatuses, onManageSubProcesses }: Props) {
  const s = useInspectorStyles();
  const patch = (p: Partial<Step>) => update((d) => updateStep(d, step.id, p));
  const [idDraft, setIdDraft] = useState(step.id);
  useEffect(() => setIdDraft(step.id), [step.id]);
  const otherSteps = def.journey.steps.filter((x) => x.id !== step.id).map((x) => ({ value: x.id, label: t(x.name, lang) }));
  const outgoing = def.journey.transitions.filter((tr) => tr.from === step.id);
  const isStart = def.journey.startStepId === step.id;

  return (
    <div data-testid="step-inspector">
      <div className={s.row}>
        <Text weight="semibold" size={400} className={s.grow}>
          {t(step.name, lang) || step.id}
        </Text>
        {isStart && <Badge color="success">{L('Start', 'البداية', lang)}</Badge>}
        {!isStart && (
          <Button size="small" appearance="subtle" icon={<FlagRegular />} onClick={() => update((d) => setStartStep(d, step.id))}>
            {L('Make start', 'اجعلها البداية', lang)}
          </Button>
        )}
        <Button
          size="small"
          appearance="subtle"
          icon={<DeleteRegular />}
          aria-label={L('Delete step', 'حذف الخطوة', lang)}
          onClick={() => {
            update((d) => deleteSteps(d, [step.id]));
            onDeleted();
          }}
        />
      </div>
      <IssueList issues={issues} lang={lang} />

      <Section title={L('General', 'عام', lang)}>
        <LocalizedInput label={L('Name', 'الاسم', lang)} value={step.name} required lang={lang} onChange={(v) => patch({ name: v ?? { en: '' } })} />
        <Field label="Id" size="small" hint={L('Renaming rewires transitions.', 'إعادة التسمية تحدّث الانتقالات.', lang)}>
          <Input
            size="small"
            value={idDraft}
            onChange={(_, d) => setIdDraft(d.value.replace(/[^A-Za-z0-9_]/g, ''))}
            onBlur={() => {
              if (!idDraft || idDraft === step.id) return setIdDraft(step.id);
              if (def.journey.steps.some((x) => x.id === idDraft)) return setIdDraft(step.id);
              update((d) => renameStepId(d, step.id, idDraft));
              onRenamed(idDraft);
            }}
          />
        </Field>
        <div className={s.row}>
          <PickField
            className={s.grow}
            label={L('Type', 'النوع', lang)}
            value={step.type}
            options={STEP_TYPES.map((x) => ({ value: x, label: x }))}
            onChange={(v) => patch({ type: (v ?? 'task') as StepType })}
          />
          <PickField
            className={s.grow}
            label={L('Lane / channel', 'المسار / القناة', lang)}
            value={step.channel}
            options={CHANNELS.map((x) => ({ value: x, label: x }))}
            onChange={(v) => patch({ channel: v as Step['channel'] })}
          />
        </div>
        <LocalizedInput label={L('Description', 'الوصف', lang)} value={step.description} lang={lang} onChange={(v) => patch({ description: v })} />
        {!isGateway(step.type) && (
          <>
            <div className={s.row}>
              <PickField
                className={s.grow}
                label={L('Form', 'النموذج', lang)}
                value={step.formId}
                emptyLabel="—"
                options={(def.forms ?? []).map((f) => ({ value: f.id, label: t(f.name, lang) }))}
                onChange={(v) => patch({ formId: v })}
              />
              <PickField
                className={s.grow}
                label={L('Case status', 'حالة الطلب', lang)}
                value={step.status}
                emptyLabel={(def.journey.statusModel ?? []).length ? '—' : L('No statuses yet', 'لا توجد حالات', lang)}
                options={(def.journey.statusModel ?? []).map((x) => ({ value: x.id, label: t(x.label, lang) }))}
                onChange={(v) => patch({ status: v })}
              />
            </div>
            {onManageStatuses && (
              <Text size={200} className={s.hint}>
                {(def.journey.statusModel ?? []).length
                  ? L('The case status is set when a case enters this step. ', 'تُعيَّن حالة الطلب عند دخول الطلب هذه الخطوة. ', lang)
                  : L('This service has no case statuses yet. ', 'لا توجد حالات طلب لهذه الخدمة بعد. ', lang)}
                <Link as="button" data-testid="manage-statuses" onClick={() => onManageStatuses(step.status)}>
                  {(def.journey.statusModel ?? []).length ? L('Edit statuses', 'تعديل الحالات', lang) : L('Add statuses', 'إضافة حالات', lang)}
                </Link>
              </Text>
            )}
            <div className={s.row}>
              <PickField
                className={s.grow}
                label={L('Actor role', 'الدور', lang)}
                value={step.actorRoleId}
                emptyLabel="—"
                options={(def.org?.roles ?? []).map((r) => ({ value: r.id, label: t(r.name, lang) }))}
                onChange={(v) => patch({ actorRoleId: v })}
              />
              <PickField
                className={s.grow}
                label={L('Assignment', 'الإسناد', lang)}
                value={step.assignmentStrategyId}
                emptyLabel="—"
                options={(def.assignmentStrategies ?? []).map((a) => ({ value: a.id, label: a.name ?? a.id }))}
                onChange={(v) => patch({ assignmentStrategyId: v })}
              />
            </div>
          </>
        )}
      </Section>

      {!isGateway(step.type) && step.type !== 'end' && (
        <Section
          title={L('Outcomes', 'النتائج', lang)}
          actions={
            <Button size="small" icon={<AddRegular />} onClick={() => update((d) => addOutcome(d, step.id))}>
              {L('Outcome', 'نتيجة', lang)}
            </Button>
          }
        >
          {(step.outcomes ?? []).map((o) => {
            const routed = outgoing.find((tr) => tr.outcomeId === o.id);
            return (
              <div key={o.id} className={s.card} data-testid="outcome-row">
                <div className={s.row}>
                  <Field label="Id" size="small" className={s.grow}>
                    <Input
                      size="small"
                      defaultValue={o.id}
                      key={o.id}
                      onBlur={(e) => {
                        const v = e.currentTarget.value.replace(/[^A-Za-z0-9_]/g, '');
                        if (v && v !== o.id && !step.outcomes?.some((x) => x.id === v)) update((d) => updateOutcome(d, step.id, o.id, { id: v }));
                      }}
                    />
                  </Field>
                  <Field label={L('Style', 'النمط', lang)} size="small">
                    <Select size="small" value={o.style ?? 'neutral'} onChange={(_, d) => update((x) => updateOutcome(x, step.id, o.id, { style: d.value as OutcomeStyle }))}>
                      <option value="positive">{L('positive', 'إيجابي', lang)}</option>
                      <option value="neutral">{L('neutral', 'محايد', lang)}</option>
                      <option value="negative">{L('negative', 'سلبي', lang)}</option>
                    </Select>
                  </Field>
                  <Button
                    size="small"
                    appearance="subtle"
                    icon={<DeleteRegular />}
                    aria-label={L('Remove outcome', 'حذف النتيجة', lang)}
                    onClick={() => update((d) => deleteOutcome(d, step.id, o.id))}
                  />
                </div>
                <LocalizedInput label={L('Label', 'التسمية', lang)} value={o.label} required lang={lang} onChange={(v) => update((d) => updateOutcome(d, step.id, o.id, { label: v ?? { en: '' } }))} />
                <div className={s.row}>
                  <Checkbox
                    label={L('Comment required', 'تعليق إلزامي', lang)}
                    checked={!!o.requiresComment}
                    onChange={(_, d) => update((x) => updateOutcome(x, step.id, o.id, { requiresComment: !!d.checked || undefined }))}
                  />
                  <Checkbox
                    label={L('Pauses SLA', 'يوقف SLA', lang)}
                    checked={!!o.pausesSla}
                    onChange={(_, d) => update((x) => updateOutcome(x, step.id, o.id, { pausesSla: !!d.checked || undefined }))}
                  />
                </div>
                {routed ? (
                  <Button size="small" appearance="transparent" onClick={() => onSelectTransition(routed.id)}>
                    → {t(def.journey.steps.find((x) => x.id === routed.to)?.name, lang) || routed.to}
                  </Button>
                ) : (
                  <Field
                    size="small"
                    label={L('Route to', 'توجيه إلى', lang)}
                    hint={L('Not routed yet: pick the next step, or drag from this step to a target.', 'غير موجهة: اختر الخطوة التالية أو اسحب من هذه الخطوة إلى الهدف.', lang)}
                  >
                    <Select
                      size="small"
                      aria-label={L(`Route ${o.id} to`, `توجيه ${o.id} إلى`, lang)}
                      value=""
                      onChange={(_, d) => d.value && update((x) => routeOutcome(x, step.id, o.id, d.value))}
                    >
                      <option value="">{L('Choose a step…', 'اختر خطوة…', lang)}</option>
                      {otherSteps.map((x) => (
                        <option key={x.value} value={x.value}>
                          {x.label || x.value}
                        </option>
                      ))}
                    </Select>
                  </Field>
                )}
              </div>
            );
          })}
        </Section>
      )}

      {step.type === 'decision' && (
        <Section title={L('Decision', 'القرار', lang)}>
          <PickField
            label={L('Evaluation', 'التقييم', lang)}
            value={step.decision?.mode ?? 'firstMatch'}
            options={[
              { value: 'firstMatch', label: L('First matching path (by priority)', 'أول مسار مطابق (حسب الأولوية)', lang) },
              { value: 'allMatches', label: L('All matching paths', 'كل المسارات المطابقة', lang) },
            ]}
            onChange={(v) => patch({ decision: { mode: v as 'firstMatch' | 'allMatches' } })}
          />
          {[...outgoing]
            .sort((a, b) => (a.isDefault ? 1 : 0) - (b.isDefault ? 1 : 0) || (a.priority ?? 0) - (b.priority ?? 0))
            .map((tr) => (
              <Button key={tr.id} size="small" appearance="subtle" onClick={() => onSelectTransition(tr.id)}>
                {tr.isDefault ? L('Default', 'افتراضي', lang) : `#${tr.priority ?? '?'}`} · {t(tr.label, lang) || tr.id} →{' '}
                {t(def.journey.steps.find((x) => x.id === tr.to)?.name, lang) || tr.to}
              </Button>
            ))}
        </Section>
      )}

      {step.type === 'parallelJoin' && (
        <Section title={L('Parallel join', 'الدمج المتوازي', lang)}>
          <div className={s.row}>
            <PickField
              className={s.grow}
              label={L('Wait for', 'انتظر', lang)}
              value={step.join?.mode ?? 'all'}
              options={[
                { value: 'all', label: L('All branches', 'كل الفروع', lang) },
                { value: 'any', label: L('Any branch', 'أي فرع', lang) },
                { value: 'quorum', label: L('Quorum (N branches)', 'نصاب (N فروع)', lang) },
              ]}
              onChange={(v) => patch({ join: { ...step.join, mode: (v ?? 'all') as JoinMode, quorum: v === 'quorum' ? (step.join?.quorum ?? 2) : undefined } })}
            />
            {step.join?.mode === 'quorum' && (
              <NumberField className={s.grow} label="N" min={1} value={step.join.quorum} onChange={(v) => patch({ join: { ...step.join!, quorum: v } })} />
            )}
          </div>
          <PickField
            label={L('Paired split', 'التفرع المقابل', lang)}
            value={step.join?.splitStepId}
            emptyLabel="—"
            options={def.journey.steps.filter((x) => x.type === 'parallelSplit').map((x) => ({ value: x.id, label: t(x.name, lang) }))}
            onChange={(v) => patch({ join: { mode: 'all', ...step.join, splitStepId: v } })}
          />
          <Checkbox
            label={L('Cancel remaining branches when the join fires', 'إلغاء الفروع المتبقية عند الدمج', lang)}
            checked={!!step.join?.cancelRemaining}
            onChange={(_, d) => patch({ join: { mode: 'all', ...step.join, cancelRemaining: !!d.checked || undefined } })}
          />
          <div className={s.row}>
            <TextField className={s.grow} label={L('Timeout (ISO 8601)', 'المهلة', lang)} placeholder="P5D" value={step.join?.timeout} onChange={(v) => patch({ join: { mode: 'all', ...step.join, timeout: v } })} />
            <PickField
              className={s.grow}
              label={L('On timeout', 'عند انتهاء المهلة', lang)}
              value={step.join?.onTimeout}
              emptyLabel="—"
              options={['continue', 'escalate', 'fail'].map((x) => ({ value: x, label: x }))}
              onChange={(v) => patch({ join: { mode: 'all', ...step.join, onTimeout: v as 'continue' | 'escalate' | 'fail' | undefined } })}
            />
          </div>
        </Section>
      )}

      {step.type === 'subProcess' && (
        <Section title={L('Sub-process', 'عملية فرعية', lang)}>
          <PickField
            label={L('Embedded sub-process', 'عملية فرعية مضمنة', lang)}
            value={step.subProcess?.subProcessId}
            emptyLabel="—"
            options={(def.subProcesses ?? []).map((x) => ({ value: x.id, label: t(x.name, lang) }))}
            onChange={(v) => patch({ subProcess: { ...step.subProcess, subProcessId: v, ...(v ? { serviceId: undefined, serviceVersion: undefined } : {}) } })}
          />
          {onManageSubProcesses && (
            <div className={s.row}>
              {step.subProcess?.subProcessId && def.subProcesses?.some((x) => x.id === step.subProcess?.subProcessId) && (
                <Button size="small" icon={<OpenRegular />} onClick={() => onManageSubProcesses(step.subProcess?.subProcessId)}>
                  {L('Open its flow', 'افتح مسارها', lang)}
                </Button>
              )}
              <Link as="button" onClick={() => onManageSubProcesses()}>
                {(def.subProcesses ?? []).length ? L('Manage sub-processes', 'إدارة العمليات الفرعية', lang) : L('Create a sub-process', 'إنشاء عملية فرعية', lang)}
              </Link>
            </div>
          )}
          <div className={s.row}>
            <TextField
              className={s.grow}
              label={L('…or another service id', '…أو معرّف خدمة أخرى', lang)}
              value={step.subProcess?.serviceId}
              onChange={(v) => patch({ subProcess: { ...step.subProcess, serviceId: v, ...(v ? { subProcessId: undefined } : {}) } })}
            />
            <TextField className={s.grow} label={L('Version', 'الإصدار', lang)} placeholder="1.x" value={step.subProcess?.serviceVersion} onChange={(v) => patch({ subProcess: { ...step.subProcess, serviceVersion: v } })} />
          </div>
          <Switch
            label={L('Wait for completion', 'انتظر الاكتمال', lang)}
            checked={step.subProcess?.waitForCompletion ?? true}
            onChange={(_, d) => patch({ subProcess: { ...step.subProcess, waitForCompletion: d.checked } })}
          />
        </Section>
      )}

      {step.type === 'approval' && <ApprovalEditor def={def} step={step} update={update} catalog={catalog} lang={lang} />}

      {step.type === 'automated' && (
        <Section title={L('Automation', 'الأتمتة', lang)}>
          <div role="group" aria-label={L('Actions to run', 'الإجراءات', lang)}>
            {(def.actions ?? []).map((a) => (
              <Checkbox
                key={a.id}
                label={a.name ?? a.id}
                checked={step.automated?.actionIds?.includes(a.id) ?? false}
                onChange={(_, d) => {
                  const cur = step.automated?.actionIds ?? [];
                  patch({ automated: { ...step.automated, actionIds: d.checked ? [...cur, a.id] : cur.filter((x) => x !== a.id) } });
                }}
              />
            ))}
          </div>
          <PickField
            label={L('Manual fallback step', 'الخطوة البديلة اليدوية', lang)}
            value={step.automated?.fallbackStepId}
            emptyLabel="—"
            options={otherSteps}
            onChange={(v) => patch({ automated: { ...step.automated, fallbackStepId: v } })}
          />
        </Section>
      )}

      {step.type === 'timer' && (
        <Section title={L('Timer', 'المؤقت', lang)}>
          <div className={s.row}>
            <TextField className={s.grow} label={L('Wait (ISO 8601)', 'الانتظار', lang)} placeholder="P3D" value={step.timer?.duration} onChange={(v) => patch({ timer: { ...step.timer, duration: v } })} />
            <TextField className={s.grow} label={L('…or until', '…أو حتى', lang)} placeholder="case.expiryDate - P30D" value={step.timer?.until} onChange={(v) => patch({ timer: { ...step.timer, until: v } })} />
          </div>
        </Section>
      )}

      {step.type === 'end' && (
        <Section title={L('End', 'النهاية', lang)}>
          <PickField
            label={L('Result', 'النتيجة', lang)}
            value={step.end?.result ?? 'success'}
            options={['success', 'rejected', 'cancelled', 'withdrawn', 'error'].map((x) => ({ value: x, label: x }))}
            onChange={(v) => patch({ end: { result: v as NonNullable<Step['end']>['result'] } })}
          />
        </Section>
      )}

      {step.type !== 'end' && step.type !== 'start' && (
        <Section title={L('Loop guard', 'حماية التكرار', lang)}>
          <Switch
            label={L('Limit how many times this step can be re-entered', 'تحديد عدد مرات إعادة الدخول', lang)}
            checked={!!step.loop}
            onChange={(_, d) => patch({ loop: d.checked ? { maxIterations: 3 } : undefined })}
          />
          {step.loop && (
            <div className={s.row}>
              <NumberField className={s.grow} label={L('Max iterations', 'الحد الأقصى', lang)} min={1} value={step.loop.maxIterations} onChange={(v) => patch({ loop: { ...step.loop!, maxIterations: v ?? 1 } })} />
              <PickField
                className={s.grow}
                label={L('Then go to', 'ثم انتقل إلى', lang)}
                value={step.loop.onExceededStepId}
                emptyLabel="—"
                options={otherSteps}
                onChange={(v) => patch({ loop: { ...step.loop!, onExceededStepId: v } })}
              />
            </div>
          )}
        </Section>
      )}

      <Section title={L('Actions', 'الإجراءات', lang)}>
        <Text size={200}>{L('On enter', 'عند الدخول', lang)}</Text>
        <ActionsEditor label={L('On enter', 'عند الدخول', lang)} value={step.onEnter} onChange={(v) => patch({ onEnter: v })} actions={def.actions ?? []} catalog={catalog} lang={lang} />
        <Text size={200}>{L('On exit', 'عند الخروج', lang)}</Text>
        <ActionsEditor label={L('On exit', 'عند الخروج', lang)} value={step.onExit} onChange={(v) => patch({ onExit: v })} actions={def.actions ?? []} catalog={catalog} lang={lang} />
      </Section>
    </div>
  );
}
