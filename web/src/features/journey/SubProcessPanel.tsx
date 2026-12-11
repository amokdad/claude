import { useEffect, useState } from 'react';
import { Badge, Button, Field, Input, Link, makeStyles, Text, tokens } from '@fluentui/react-components';
import { AddRegular, DeleteRegular, DismissRegular, FlowchartRegular, OpenRegular } from '@fluentui/react-icons';
import type { ServiceDefinition, SubProcess } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import { EmptyState } from '@/shared/States';
import { useDefinition } from '@/state/DefinitionContext';
import { LocalizedInput, useInspectorStyles } from './controls';
import { L } from './labels';
import { addSubProcess, callersOf, deleteSubProcess, isEmptySubProcess, renameSubProcessId, updateSubProcess } from './subprocesses';

const useStyles = makeStyles({
  list: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS, margin: 0, padding: 0, listStyleType: 'none' },
  item: {
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalS,
    padding: tokens.spacingHorizontalS,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusLarge,
    background: tokens.colorNeutralBackground1,
  },
  muted: { color: tokens.colorNeutralForeground3 },
  usage: { display: 'flex', flexWrap: 'wrap', gap: tokens.spacingHorizontalXS, alignItems: 'baseline' },
});

interface Props {
  def: ServiceDefinition;
  update: (fn: (d: ServiceDefinition) => ServiceDefinition) => void;
  lang: Lang;
  /** Open a sub-process's flow for editing (the Journey page shows it on the canvas). */
  onEdit?: (id: string) => void;
  onSelectStep?: (id: string, subProcessId?: string) => void;
  onClose?: () => void;
}

/** Self-contained sub-process list bound to the open definition (for the wizard and other pages). */
export function SubProcessesEditor({ onEdit }: { onEdit?: (id: string) => void }) {
  const { definition, update, lang } = useDefinition();
  return <SubProcessPanel def={definition} update={update} lang={lang} onEdit={onEdit} />;
}

/**
 * Reusable embedded journeys that Sub-process steps call: create, name (EN/AR), change id,
 * delete, see which steps call it, and open its flow on the canvas.
 */
export function SubProcessPanel({ def, update, lang, onEdit, onSelectStep, onClose }: Props) {
  const s = useStyles();
  const ui = useInspectorStyles();
  const list = def.subProcesses ?? [];

  const add = () => {
    const r = addSubProcess(def);
    update((d) => (d === def ? r.definition : addSubProcess(d).definition));
  };

  return (
    <div data-testid="subprocess-panel">
      <div className={ui.row}>
        <Text weight="semibold" size={400} className={ui.grow}>
          {L('Sub-processes', 'العمليات الفرعية', lang)}
        </Text>
        <Button size="small" appearance="primary" icon={<AddRegular />} onClick={add}>
          {L('Add sub-process', 'إضافة عملية فرعية', lang)}
        </Button>
        {onClose && <Button size="small" appearance="subtle" icon={<DismissRegular />} aria-label={L('Close', 'إغلاق', lang)} onClick={onClose} />}
      </div>
      <Text size={200} block className={s.muted} style={{ marginBlock: tokens.spacingVerticalS }}>
        {L(
          'A sub-process is a reusable flow (for example an inspection or a payment) that a Sub-process step runs. Build its steps on the canvas with Edit flow.',
          'العملية الفرعية مسار قابل لإعادة الاستخدام (مثل التفتيش أو الدفع) تشغّله خطوة عملية فرعية. ابنِ خطواتها على اللوحة عبر تعديل المسار.',
          lang,
        )}
      </Text>
      {list.length === 0 ? (
        <EmptyState icon={<FlowchartRegular />} title={L('No sub-processes yet', 'لا توجد عمليات فرعية بعد', lang)}>
          <Button size="small" icon={<AddRegular />} onClick={add}>
            {L('Add sub-process', 'إضافة عملية فرعية', lang)}
          </Button>
        </EmptyState>
      ) : (
        <ul className={s.list}>
          {list.map((p) => (
            <SubProcessItem key={p.id} def={def} p={p} update={update} lang={lang} onEdit={onEdit} onSelectStep={onSelectStep} />
          ))}
        </ul>
      )}
    </div>
  );
}

function SubProcessItem({ def, p, update, lang, onEdit, onSelectStep }: { def: ServiceDefinition; p: SubProcess } & Omit<Props, 'def' | 'onClose'>) {
  const s = useStyles();
  const ui = useInspectorStyles();
  const [idDraft, setIdDraft] = useState(p.id);
  const [confirm, setConfirm] = useState(false);
  useEffect(() => setIdDraft(p.id), [p.id]);
  const callers = callersOf(def, p.id);
  const work = p.journey.steps.filter((x) => x.type !== 'start' && x.type !== 'end').length;
  const taken = idDraft !== p.id && (def.subProcesses ?? []).some((x) => x.id === idDraft);
  const idError = !/^[a-zA-Z][a-zA-Z0-9_-]*$/.test(idDraft)
    ? L('Start with a letter; letters, digits, _ and - only.', 'ابدأ بحرف؛ أحرف وأرقام و _ و - فقط.', lang)
    : taken
      ? L('Another sub-process already uses this id.', 'معرف مستخدم لعملية فرعية أخرى.', lang)
      : undefined;

  return (
    <li className={s.item} data-testid="subprocess-row">
      <div className={ui.row} style={{ alignItems: 'center' }}>
        <Text weight="semibold" className={ui.grow}>
          {t(p.name, lang) || p.id}
        </Text>
        {isEmptySubProcess(p) ? (
          <Badge size="small" appearance="tint" color="warning">
            {L('No steps yet', 'لا خطوات بعد', lang)}
          </Badge>
        ) : (
          <Badge size="small" appearance="tint" color="informative">
            {work} {L('steps', 'خطوات', lang)}
          </Badge>
        )}
        {onEdit && (
          <Button size="small" icon={<OpenRegular />} onClick={() => onEdit(p.id)}>
            {L('Edit flow', 'تعديل المسار', lang)}
          </Button>
        )}
      </div>
      <LocalizedInput label={L('Name', 'الاسم', lang)} value={p.name} required lang={lang} onChange={(v) => update((d) => updateSubProcess(d, p.id, { name: v ?? { en: '' } }))} />
      <Field label="Id" size="small" validationState={idError ? 'error' : 'none'} validationMessage={idError} hint={idError ? undefined : L('Renaming updates the steps that call it.', 'إعادة التسمية تحدّث الخطوات التي تستدعيها.', lang)}>
        <Input
          size="small"
          value={idDraft}
          onChange={(_, d) => setIdDraft(d.value.replace(/\s+/g, ''))}
          onBlur={() => {
            if (idError || idDraft === p.id) return setIdDraft(p.id);
            update((d) => renameSubProcessId(d, p.id, idDraft));
          }}
        />
      </Field>
      <div className={s.usage}>
        <Text size={200} className={s.muted}>
          {L('Called by:', 'تستدعيها:', lang)}
        </Text>
        {callers.length === 0 ? (
          <Text size={200} className={s.muted}>
            {L('no step yet. Add a Sub-process step and pick it.', 'لا توجد خطوة بعد. أضف خطوة عملية فرعية واخترها.', lang)}
          </Text>
        ) : (
          callers.map(({ step, in: inId }, i) => (
            <Text size={200} key={`${inId ?? ''}/${step.id}`}>
              <Link as="button" disabled={!onSelectStep} onClick={() => onSelectStep?.(step.id, inId)}>
                {t(step.name, lang) || step.id}
              </Link>
              {i < callers.length - 1 ? ',' : ''}
            </Text>
          ))
        )}
      </div>
      <div className={ui.row}>
        {confirm ? (
          <>
            <Text size={200} className={ui.grow}>
              {callers.length
                ? L(`Delete? ${callers.length} step(s) will need a new target.`, `حذف؟ ستحتاج ${callers.length} خطوة إلى هدف جديد.`, lang)
                : L('Delete this sub-process and its flow?', 'حذف هذه العملية الفرعية ومسارها؟', lang)}
            </Text>
            <Button size="small" onClick={() => setConfirm(false)}>
              {L('Cancel', 'إلغاء', lang)}
            </Button>
            <Button size="small" appearance="primary" icon={<DeleteRegular />} onClick={() => update((d) => deleteSubProcess(d, p.id))}>
              {L('Delete', 'حذف', lang)}
            </Button>
          </>
        ) : (
          <>
            <span className={ui.grow} />
            <Button size="small" appearance="subtle" icon={<DeleteRegular />} onClick={() => setConfirm(true)}>
              {L('Delete sub-process', 'حذف العملية الفرعية', lang)}
            </Button>
          </>
        )}
      </div>
    </li>
  );
}
