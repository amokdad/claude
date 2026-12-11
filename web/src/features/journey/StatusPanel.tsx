import { useEffect, useState } from 'react';
import { Badge, Button, Field, Input, Link, makeStyles, mergeClasses, shorthands, Switch, Text, tokens, Tooltip } from '@fluentui/react-components';
import {
  AddRegular,
  ArrowDownRegular,
  ArrowUpRegular,
  ChevronDownRegular,
  ChevronUpRegular,
  DeleteRegular,
  DismissRegular,
  EyeOffRegular,
  EyeRegular,
  TagMultipleRegular,
} from '@fluentui/react-icons';
import type { ServiceDefinition, StatusCategory } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import { EmptyState } from '@/shared/States';
import { useDefinition } from '@/state/DefinitionContext';
import { LocalizedInput, PickField, useInspectorStyles } from './controls';
import { L } from './labels';
import {
  addStarterStatuses,
  addStatus,
  deleteStatus,
  isValidStatusId,
  moveStatus,
  renameStatusId,
  STATUS_CATEGORIES,
  stepsUsingStatus,
  updateStatus,
} from './statuses';

const CATEGORY_COLOR: Record<StatusCategory, 'brand' | 'warning' | 'success' | 'danger' | 'informative'> = {
  open: 'brand',
  pending: 'warning',
  closedSuccess: 'success',
  closedFailure: 'danger',
  cancelled: 'informative',
};

const useStyles = makeStyles({
  list: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS, margin: 0, padding: 0, listStyleType: 'none' },
  item: {
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusLarge,
    background: tokens.colorNeutralBackground1,
    overflow: 'hidden',
  },
  itemOpen: { ...shorthands.borderColor(tokens.colorBrandStroke1), boxShadow: tokens.shadow4 },
  summary: {
    display: 'flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalXS,
    paddingBlock: tokens.spacingVerticalXS,
    paddingInlineStart: tokens.spacingHorizontalS,
    paddingInlineEnd: tokens.spacingHorizontalXS,
  },
  order: { color: tokens.colorNeutralForeground3, minWidth: '18px', textAlign: 'center' },
  title: {
    flex: '1 1 auto',
    minWidth: 0,
    display: 'flex',
    flexDirection: 'column',
    cursor: 'pointer',
    textAlign: 'start',
    background: 'none',
    border: 'none',
    padding: 0,
    color: 'inherit',
    font: 'inherit',
  },
  ellipsis: { overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' },
  muted: { color: tokens.colorNeutralForeground3 },
  body: {
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalS,
    padding: tokens.spacingHorizontalS,
    borderBlockStartWidth: '1px',
    borderBlockStartStyle: 'solid',
    borderBlockStartColor: tokens.colorNeutralStroke2,
    background: tokens.colorNeutralBackground2,
  },
  usage: { display: 'flex', flexWrap: 'wrap', gap: tokens.spacingHorizontalXS, alignItems: 'baseline' },
});

interface Props {
  def: ServiceDefinition;
  update: (fn: (d: ServiceDefinition) => ServiceDefinition) => void;
  lang: Lang;
  /** Status to open on first render (e.g. the one the selected step uses). */
  focusId?: string;
  onSelectStep?: (id: string, subProcessId?: string) => void;
  onClose?: () => void;
}

/** Self-contained status editor bound to the open definition (for the wizard and other pages). */
export function StatusesEditor({ onSelectStep }: { onSelectStep?: Props['onSelectStep'] }) {
  const { definition, update, lang } = useDefinition();
  return <StatusPanel def={definition} update={update} lang={lang} onSelectStep={onSelectStep} />;
}

/**
 * Case statuses of the service (journey.statusModel): add, rename in EN/AR, reorder, categorise,
 * show/hide on the applicant portal, delete. Steps pick one of these in "Case status".
 */
export function StatusPanel({ def, update, lang, focusId, onSelectStep, onClose }: Props) {
  const s = useStyles();
  const ui = useInspectorStyles();
  const statuses = def.journey.statusModel ?? [];
  const [openId, setOpenId] = useState<string | undefined>(focusId);

  const add = () => {
    const r = addStatus(def);
    update((d) => (d === def ? r.definition : addStatus(d).definition));
    setOpenId(r.id);
  };

  return (
    <div data-testid="status-panel">
      <div className={ui.row}>
        <Text weight="semibold" size={400} className={ui.grow}>
          {L('Case statuses', 'حالات الطلب', lang)}
        </Text>
        <Button size="small" appearance="primary" icon={<AddRegular />} onClick={add}>
          {L('Add status', 'إضافة حالة', lang)}
        </Button>
        {onClose && <Button size="small" appearance="subtle" icon={<DismissRegular />} aria-label={L('Close', 'إغلاق', lang)} onClick={onClose} />}
      </div>
      <Text size={200} block className={s.muted} style={{ marginBlock: tokens.spacingVerticalS }}>
        {L(
          'Each step can set one of these when a case reaches it. They become the choices of the generated Case status column; the order here is the order shown to staff and applicants.',
          'يمكن لكل خطوة تعيين إحدى هذه الحالات عند وصول الطلب إليها. تصبح خيارات عمود حالة الطلب المُنشأ، والترتيب هنا هو ترتيب العرض للموظفين ومقدمي الطلبات.',
          lang,
        )}
      </Text>

      {statuses.length === 0 ? (
        <EmptyState icon={<TagMultipleRegular />} title={L('No statuses yet', 'لا توجد حالات بعد', lang)}>
          <div className={ui.row} style={{ justifyContent: 'center' }}>
            <Button size="small" icon={<AddRegular />} onClick={add}>
              {L('Add status', 'إضافة حالة', lang)}
            </Button>
            <Button size="small" onClick={() => update(addStarterStatuses)}>
              {L('Use a starter set', 'استخدم مجموعة جاهزة', lang)}
            </Button>
          </div>
        </EmptyState>
      ) : (
        <ol className={s.list} aria-label={L('Case statuses', 'حالات الطلب', lang)}>
          {statuses.map((st, i) => {
            const open = openId === st.id;
            const used = stepsUsingStatus(def, st.id);
            const visible = st.visibleToApplicant !== false;
            const cat = STATUS_CATEGORIES.find((c) => c.value === st.category);
            return (
              <li key={st.id} className={mergeClasses(s.item, open && s.itemOpen)} data-testid="status-row">
                <div className={s.summary}>
                  <Text size={200} className={s.order}>
                    {i + 1}
                  </Text>
                  <button type="button" className={s.title} aria-expanded={open} onClick={() => setOpenId(open ? undefined : st.id)}>
                    <Text weight="semibold" className={s.ellipsis}>
                      {t(st.label, lang) || st.id}
                    </Text>
                    <Text size={200} className={mergeClasses(s.muted, s.ellipsis)}>
                      {used.length === 1 ? L('1 step', 'خطوة واحدة', lang) : `${used.length} ${L('steps', 'خطوات', lang)}`} · <bdi>{lang === 'ar' ? st.label.en : st.label.ar ?? '—'}</bdi>
                    </Text>
                  </button>
                  {cat && st.category && (
                    <Badge size="small" appearance="tint" color={CATEGORY_COLOR[st.category]}>
                      {L(cat.en.split(' (')[0], cat.ar.split(' (')[0], lang)}
                    </Badge>
                  )}
                  <Tooltip content={visible ? L('Visible to applicant', 'ظاهرة لمقدم الطلب', lang) : L('Hidden from applicant', 'مخفية عن مقدم الطلب', lang)} relationship="label">
                    <span className={s.muted} style={{ display: 'inline-flex' }}>
                      {visible ? <EyeRegular /> : <EyeOffRegular />}
                    </span>
                  </Tooltip>
                  <Button size="small" appearance="subtle" icon={<ArrowUpRegular />} disabled={i === 0} aria-label={L('Move up', 'تحريك لأعلى', lang)} onClick={() => update((d) => moveStatus(d, st.id, -1))} />
                  <Button
                    size="small"
                    appearance="subtle"
                    icon={<ArrowDownRegular />}
                    disabled={i === statuses.length - 1}
                    aria-label={L('Move down', 'تحريك لأسفل', lang)}
                    onClick={() => update((d) => moveStatus(d, st.id, 1))}
                  />
                  <Button
                    size="small"
                    appearance="subtle"
                    icon={open ? <ChevronUpRegular /> : <ChevronDownRegular />}
                    aria-label={open ? L('Collapse', 'طي', lang) : L('Edit', 'تعديل', lang)}
                    onClick={() => setOpenId(open ? undefined : st.id)}
                  />
                </div>
                {open && (
                  <StatusEditor
                    def={def}
                    id={st.id}
                    update={update}
                    lang={lang}
                    onRenamed={setOpenId}
                    onDeleted={() => setOpenId(undefined)}
                    onSelectStep={onSelectStep}
                  />
                )}
              </li>
            );
          })}
        </ol>
      )}
    </div>
  );
}

function StatusEditor({
  def,
  id,
  update,
  lang,
  onRenamed,
  onDeleted,
  onSelectStep,
}: {
  def: ServiceDefinition;
  id: string;
  update: Props['update'];
  lang: Lang;
  onRenamed: (id: string) => void;
  onDeleted: () => void;
  onSelectStep?: (id: string, subProcessId?: string) => void;
}) {
  const s = useStyles();
  const ui = useInspectorStyles();
  const st = (def.journey.statusModel ?? []).find((x) => x.id === id);
  const [idDraft, setIdDraft] = useState(id);
  const [confirmDelete, setConfirmDelete] = useState(false);
  useEffect(() => setIdDraft(id), [id]);
  if (!st) return null;
  const used = stepsUsingStatus(def, id);
  const idTaken = idDraft !== id && (def.journey.statusModel ?? []).some((x) => x.id === idDraft);
  const idError = !idDraft ? L('Id is required.', 'المعرف مطلوب.', lang) : !isValidStatusId(idDraft) ? L('Start with a letter; letters, digits, _ and - only.', 'ابدأ بحرف؛ أحرف وأرقام و _ و - فقط.', lang) : idTaken ? L('Another status already uses this id.', 'معرف مستخدم لحالة أخرى.', lang) : undefined;

  return (
    <div className={s.body} data-testid="status-editor">
      <LocalizedInput label={L('Label', 'التسمية', lang)} value={st.label} required lang={lang} onChange={(v) => update((d) => updateStatus(d, id, { label: v ?? { en: '' } }))} />
      <div className={ui.row}>
        <Field
          className={ui.grow}
          label="Id"
          size="small"
          validationState={idError ? 'error' : 'none'}
          validationMessage={idError}
          hint={idError ? undefined : L('Renaming updates steps, SLA and mappings.', 'إعادة التسمية تحدّث الخطوات واتفاقية الخدمة والربط.', lang)}
        >
          <Input
            size="small"
            value={idDraft}
            onChange={(_, d) => setIdDraft(d.value.replace(/\s+/g, ''))}
            onBlur={() => {
              if (idError || idDraft === id) return setIdDraft(id);
              update((d) => renameStatusId(d, id, idDraft));
              onRenamed(idDraft);
            }}
          />
        </Field>
        <PickField
          className={ui.grow}
          label={L('Category', 'الفئة', lang)}
          value={st.category}
          emptyLabel="—"
          options={STATUS_CATEGORIES.map((c) => ({ value: c.value, label: L(c.en, c.ar, lang) }))}
          onChange={(v) => update((d) => updateStatus(d, id, { category: v as StatusCategory | undefined }))}
        />
      </div>
      <Switch
        checked={st.visibleToApplicant !== false}
        label={L('Visible to applicant on the portal', 'ظاهرة لمقدم الطلب في البوابة', lang)}
        onChange={(_, d) => update((x) => updateStatus(x, id, { visibleToApplicant: d.checked }))}
      />
      <div className={s.usage}>
        <Text size={200} className={s.muted}>
          {L('Set by:', 'تُعيّنها:', lang)}
        </Text>
        {used.length === 0 ? (
          <Text size={200} className={s.muted}>
            {L('no step yet. Pick it in a step’s Case status.', 'لا توجد خطوة بعد. اخترها في حالة الطلب للخطوة.', lang)}
          </Text>
        ) : (
          used.map(({ step, subProcessId }, i) => (
            <Text size={200} key={`${subProcessId ?? ''}/${step.id}`}>
              <Link as="button" disabled={!onSelectStep} onClick={() => onSelectStep?.(step.id, subProcessId)}>
                {t(step.name, lang) || step.id}
                {subProcessId ? ` (${t(def.subProcesses?.find((p) => p.id === subProcessId)?.name, lang) || subProcessId})` : ''}
              </Link>
              {i < used.length - 1 ? ',' : ''}
            </Text>
          ))
        )}
      </div>
      <div className={ui.row}>
        {confirmDelete ? (
          <>
            <Text size={200} className={ui.grow}>
              {used.length
                ? L(`Delete? ${used.length} step(s) will lose their case status.`, `حذف؟ ستفقد ${used.length} خطوة حالة الطلب.`, lang)
                : L('Delete this status?', 'حذف هذه الحالة؟', lang)}
            </Text>
            <Button size="small" onClick={() => setConfirmDelete(false)}>
              {L('Cancel', 'إلغاء', lang)}
            </Button>
            <Button
              size="small"
              appearance="primary"
              icon={<DeleteRegular />}
              onClick={() => {
                update((d) => deleteStatus(d, id));
                onDeleted();
              }}
            >
              {L('Delete', 'حذف', lang)}
            </Button>
          </>
        ) : (
          <>
            <span className={ui.grow} />
            <Button size="small" appearance="subtle" icon={<DeleteRegular />} onClick={() => setConfirmDelete(true)}>
              {L('Delete status', 'حذف الحالة', lang)}
            </Button>
          </>
        )}
      </div>
    </div>
  );
}
