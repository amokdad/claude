import { useState } from 'react';
import { makeStyles, mergeClasses } from '@fluentui/react-components';
import type { Form, ServiceDefinition, Step } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import { isVisible, validateForm, type Values } from '../evaluate';
import { SectionBody } from './SectionBody';

export const MD_TX = {
  en: { save: 'Save', saveClose: 'Save & close', assign: 'Assign', outcome: 'Outcome', general: 'General', timeline: 'Timeline', comment: 'Comment required', saved: 'Saved', fix: 'Fix the highlighted fields before completing the step.', done: (o: string) => `Step completed: ${o}` },
  ar: { save: 'حفظ', saveClose: 'حفظ وإغلاق', assign: 'تعيين', outcome: 'القرار', general: 'عام', timeline: 'المخطط الزمني', comment: 'التعليق مطلوب', saved: 'تم الحفظ', fix: 'صحّح الحقول المحددة قبل إكمال الخطوة.', done: (o: string) => `اكتملت الخطوة: ${o}` },
};

const useStyles = makeStyles({
  frame: { background: '#faf9f8', color: '#323130', borderRadius: '8px', overflow: 'hidden', border: '1px solid #ddd', fontFamily: "'Segoe UI', 'Noto Sans Arabic', sans-serif", fontSize: '14px' },
  bar: { display: 'flex', gap: '2px', padding: '4px 8px', background: '#fff', borderBottom: '1px solid #edebe9', flexWrap: 'wrap' },
  cmd: { padding: '6px 10px', border: 'none', background: 'none', cursor: 'pointer', fontSize: '13px', color: '#323130', borderRadius: '4px', ':hover': { background: '#f3f2f1' } },
  positive: { color: '#107c10', fontWeight: 600 },
  negative: { color: '#a4262c', fontWeight: 600 },
  head: { padding: '12px 16px', background: '#fff' },
  h2: { margin: 0, fontSize: '20px', fontWeight: 600 },
  sub: { color: '#605e5c', fontSize: '13px' },
  bpf: { display: 'flex', padding: '8px 16px', background: '#fff', borderTop: '1px solid #edebe9', borderBottom: '1px solid #edebe9', gap: '4px', overflowX: 'auto' },
  stage: { padding: '4px 12px', fontSize: '12px', color: '#605e5c', background: '#f3f2f1', borderRadius: '12px', whiteSpace: 'nowrap' },
  stageOn: { color: '#fff', background: '#0f6cbd', borderRadius: '12px', fontWeight: 600 },
  stageDone: { color: '#107c10' },
  tabs: { display: 'flex', gap: '16px', padding: '0 16px', background: '#fff', fontSize: '13px' },
  tab: { padding: '6px 0', borderBottom: '2px solid transparent' },
  tabOn: { borderBottomColor: '#0f6cbd', fontWeight: 600 },
  body: { padding: '12px 16px', display: 'flex', flexDirection: 'column', gap: '12px' },
  card: { background: '#fff', borderRadius: '6px', boxShadow: '0 1px 2px rgba(0,0,0,.12)', padding: '12px' },
  cardTitle: { margin: '0 0 8px', fontSize: '15px', fontWeight: 600 },
  msg: { padding: '6px 12px', fontSize: '13px', background: '#dff6dd' },
  err: { padding: '6px 12px', fontSize: '13px', background: '#fde7e9' },
});

export interface ModelDrivenPreviewProps {
  definition: ServiceDefinition;
  form: Form;
  step: Step;
  lang: Lang;
  values: Values;
  selectedFieldId?: string;
  onValues: (v: Values) => void;
  onSelectField?: (id: string) => void;
}

/** Dynamics 365 model-driven form for back-office steps: command bar with outcomes, BPF, sections. */
export function ModelDrivenPreview({ definition, form, step, lang, values, selectedFieldId, onValues, onSelectField }: ModelDrivenPreviewProps) {
  const s = useStyles();
  const L = MD_TX[lang];
  const [showErrors, setShowErrors] = useState(false);
  const [message, setMessage] = useState<{ ok: boolean; text: string }>();

  const stages = definition.journey.steps.filter((x) => x.channel === 'backoffice' && ['task', 'approval'].includes(x.type));
  const at = stages.findIndex((x) => x.id === step.id);
  const errors = validateForm(form, values);
  const caseTable = definition.data?.tables?.find((x) => x.logicalName === form.table);
  const recordNo = `${definition.metadata.code ?? 'REQ'}-${new Date().getFullYear()}-00417`;

  const complete = (label: string) => {
    if (Object.keys(errors).length) {
      setShowErrors(true);
      setMessage({ ok: false, text: L.fix });
      return;
    }
    setMessage({ ok: true, text: L.done(label) });
  };

  return (
    <div className={s.frame} data-testid="model-driven-preview">
      <div className={s.bar} role="toolbar" aria-label="Command bar">
        <button type="button" className={s.cmd} onClick={() => setMessage({ ok: true, text: L.saved })}>
          💾 {L.save}
        </button>
        <button type="button" className={s.cmd}>
          {L.saveClose}
        </button>
        <button type="button" className={s.cmd}>
          {L.assign}
        </button>
        {(step.outcomes ?? []).map((o) => (
          <button
            key={o.id}
            type="button"
            className={mergeClasses(s.cmd, o.style === 'positive' && s.positive, o.style === 'negative' && s.negative)}
            onClick={() => complete(t(o.label, lang))}
            title={o.requiresComment ? L.comment : undefined}
          >
            {t(o.label, lang)}
          </button>
        ))}
      </div>
      {message && (
        <div className={message.ok ? s.msg : s.err} role={message.ok ? 'status' : 'alert'}>
          {message.text}
        </div>
      )}
      <div className={s.head}>
        <h2 className={s.h2}>
          <span dir="ltr">{recordNo}</span>
        </h2>
        <div className={s.sub}>
          {t(caseTable?.displayName, lang) || form.table} · {t(step.name, lang)}
        </div>
      </div>
      {stages.length > 0 && (
        <div className={s.bpf} aria-label="Business process flow">
          {stages.map((x, i) => (
            <span key={x.id} className={mergeClasses(s.stage, i === at && s.stageOn, i < at && s.stageDone)} aria-current={i === at ? 'step' : undefined}>
              {i < at ? '✓ ' : ''}
              {t(x.name, lang)}
            </span>
          ))}
        </div>
      )}
      <div className={s.tabs} role="tablist">
        <span className={mergeClasses(s.tab, s.tabOn)} role="tab" aria-selected>
          {L.general}
        </span>
        <span className={s.tab} role="tab" aria-selected={false}>
          {L.timeline}
        </span>
      </div>
      <div className={s.body}>
        {form.sections
          .filter((x) => isVisible(x, values))
          .map((section) => (
            <div className={s.card} key={section.id}>
              <h3 className={s.cardTitle}>{t(section.label, lang)}</h3>
              <SectionBody
                definition={definition}
                section={section}
                values={values}
                errors={showErrors ? errors : {}}
                lang={lang}
                selectedFieldId={selectedFieldId}
                onChange={(id, v) => onValues({ ...values, [id]: v })}
                onSelectField={onSelectField}
              />
            </div>
          ))}
      </div>
    </div>
  );
}
