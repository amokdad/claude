import { useMemo, useState } from 'react';
import { makeStyles, mergeClasses } from '@fluentui/react-components';
import type { Form, LocalizedText, ServiceDefinition, Step } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import { isVisible, validateSection, type Values } from '../evaluate';
import { SectionBody } from './SectionBody';

export const PP_TX = {
  en: {
    portal: 'e-Services portal',
    account: 'My account',
    requests: 'My requests',
    required: 'Fields marked * are required',
    step: (i: number, n: number, name: string) => `Step ${i} of ${n} · ${name}`,
    previous: 'Previous',
    next: 'Next',
    submit: 'Submit',
    saveDraft: 'Save draft',
    saved: 'Draft saved. You can resume it from My requests.',
    summary: 'The form could not be submitted for the following reasons:',
    done: 'Thank you. Your request has been submitted.',
    reference: 'Reference number',
    again: 'Start again',
    noFields: 'This step has no fields yet.',
  },
  ar: {
    portal: 'بوابة الخدمات الإلكترونية',
    account: 'حسابي',
    requests: 'طلباتي',
    required: 'الحقول المشار إليها بـ * مطلوبة',
    step: (i: number, n: number, name: string) => `الخطوة ${i} من ${n} · ${name}`,
    previous: 'السابق',
    next: 'التالي',
    submit: 'إرسال',
    saveDraft: 'حفظ كمسودة',
    saved: 'تم حفظ المسودة. يمكنك استكمالها من طلباتي.',
    summary: 'تعذر إرسال النموذج للأسباب التالية:',
    done: 'شكرًا لك. تم إرسال طلبك.',
    reference: 'الرقم المرجعي',
    again: 'البدء من جديد',
    noFields: 'لا توجد حقول في هذه الخطوة بعد.',
  },
};

const useStyles = makeStyles({
  frame: { background: '#fff', color: '#222', borderRadius: '8px', overflow: 'hidden', border: '1px solid #ddd', fontFamily: "'Segoe UI', 'Noto Sans Arabic', sans-serif" },
  top: { display: 'flex', alignItems: 'center', gap: '10px', padding: '10px 16px', background: '#0b3d5c', color: '#fff', fontSize: '14px' },
  logo: { width: '22px', height: '22px', borderRadius: '50%', background: '#d4a017' },
  spacer: { flex: 1 },
  body: { padding: '16px 20px', display: 'flex', flexDirection: 'column', gap: '12px' },
  h2: { margin: 0, fontSize: '22px', fontWeight: 600 },
  muted: { color: '#555', fontSize: '13px' },
  progress: { display: 'flex', gap: '6px' },
  dot: { flex: 1, height: '6px', borderRadius: '3px', background: '#e0e0e0' },
  dotOn: { background: '#0b3d5c' },
  stepper: { display: 'flex', gap: '12px', flexWrap: 'wrap', fontSize: '13px', color: '#666' },
  stepOn: { color: '#0b3d5c', fontWeight: 600 },
  summary: { border: '1px solid #c50f1f', background: '#fdf3f4', padding: '8px 12px', borderRadius: '4px', fontSize: '13px', '& ul': { margin: '4px 0 0', paddingInlineStart: '18px' } },
  ok: { border: '1px solid #107c10', background: '#f1faf1', padding: '8px 12px', borderRadius: '4px', fontSize: '13px' },
  section: { margin: 0, fontSize: '16px', fontWeight: 600, borderBottom: '1px solid #eee', paddingBottom: '4px' },
  buttons: { display: 'flex', gap: '8px', justifyContent: 'flex-end', borderTop: '1px solid #eee', paddingTop: '12px' },
  btn: { padding: '6px 16px', borderRadius: '4px', border: '1px solid #0b3d5c', background: '#fff', color: '#0b3d5c', cursor: 'pointer', fontSize: '14px' },
  primary: { background: '#0b3d5c', color: '#fff' },
});

export interface PowerPagesPreviewProps {
  definition: ServiceDefinition;
  form: Form;
  step: Step;
  lang: Lang;
  values: Values;
  page: number;
  selectedFieldId?: string;
  onValues: (v: Values) => void;
  onPage: (p: number) => void;
  onSelectField?: (id: string) => void;
  onSaveDraft?: () => void;
}

/** Power Pages multistep form: one wizard page per visible section (or one page when wizard is off). */
export function PowerPagesPreview(props: PowerPagesPreviewProps) {
  const { definition, form, step, lang, values, page, selectedFieldId, onValues, onPage, onSelectField, onSaveDraft } = props;
  const s = useStyles();
  const L = PP_TX[lang];
  const [touched, setTouched] = useState<Set<string>>(new Set());
  const [summary, setSummary] = useState<LocalizedText[]>();
  const [notice, setNotice] = useState<'saved' | 'done'>();

  const pages = useMemo(() => {
    const visible = form.sections.filter((x) => isVisible(x, values));
    return form.wizard ? visible.map((x) => [x]) : [visible];
  }, [form, values]);
  const current = Math.min(page, Math.max(0, pages.length - 1));
  const sections = pages[current] ?? [];
  const last = current >= pages.length - 1;

  const allErrors: Record<string, LocalizedText> = Object.assign({}, ...sections.map((x) => validateSection(x, values)));
  const shown = Object.fromEntries(Object.entries(allErrors).filter(([id]) => touched.has(id)));

  const setValue = (id: string, v: unknown) => {
    onValues({ ...values, [id]: v });
    setTouched((p) => new Set(p).add(id));
    setNotice(undefined);
  };

  const advance = () => {
    const ids = sections.flatMap((x) => x.fields.map((f) => f.id));
    setTouched((p) => new Set([...p, ...ids]));
    const msgs = Object.entries(allErrors).map(([id, m]) => {
      const f = sections.flatMap((x) => x.fields).find((x) => x.id === id)!;
      return { en: `${f.label.en}: ${m.en}`, ar: `${f.label.ar ?? f.label.en}: ${m.ar ?? m.en}` };
    });
    if (msgs.length) {
      setSummary(msgs);
      return;
    }
    setSummary(undefined);
    if (last) setNotice('done');
    else onPage(current + 1);
  };

  const reference = `${definition.metadata.code ?? 'REQ'}-${new Date().getFullYear()}-00418`;
  const portalSteps = definition.journey.steps.filter((x) => x.channel === 'portal' && x.formId);
  const stepIndex = portalSteps.findIndex((x) => x.id === step.id);

  return (
    <div className={s.frame} data-testid="power-pages-preview">
      <div className={s.top}>
        <span className={s.logo} />
        <b>{L.portal}</b>
        <span className={s.spacer} />
        <span>{L.requests}</span>
        <span>{L.account}</span>
      </div>
      <div className={s.body}>
        <h2 className={s.h2}>{t(step.type === 'start' ? definition.metadata.name : step.name, lang)}</h2>
        <div className={s.muted}>
          {stepIndex >= 0 && `${L.step(stepIndex + 1, portalSteps.length, t(step.name, lang))} · `}
          {L.required}
        </div>
        {pages.length > 1 && (
          <>
            <div className={s.progress} aria-hidden>
              {pages.map((_, i) => (
                <span key={i} className={mergeClasses(s.dot, i <= current && s.dotOn)} />
              ))}
            </div>
            <nav className={s.stepper} aria-label="Form steps">
              {pages.map((p, i) => (
                <span key={p[0].id} className={i === current ? s.stepOn : undefined} aria-current={i === current ? 'step' : undefined}>
                  {i + 1}. {t(p[0].label, lang)}
                </span>
              ))}
            </nav>
          </>
        )}
        {notice === 'done' ? (
          <div className={s.ok} role="status">
            <p>{L.done}</p>
            <p>
              {L.reference}: <b dir="ltr">{reference}</b>
            </p>
            <button
              type="button"
              className={s.btn}
              onClick={() => {
                onValues({});
                setTouched(new Set());
                setNotice(undefined);
                onPage(0);
              }}
            >
              {L.again}
            </button>
          </div>
        ) : (
          <>
            {notice === 'saved' && (
              <div className={s.ok} role="status">
                {L.saved}
              </div>
            )}
            {summary && (
              <div className={s.summary} role="alert">
                {L.summary}
                <ul>
                  {summary.map((m, i) => (
                    <li key={i}>{t(m, lang)}</li>
                  ))}
                </ul>
              </div>
            )}
            {sections.length === 0 || sections.every((x) => x.fields.length === 0) ? <div className={s.muted}>{L.noFields}</div> : null}
            {sections.map((section) => (
              <div key={section.id}>
                <h3 className={s.section}>{t(section.label, lang)}</h3>
                <SectionBody
                  definition={definition}
                  section={section}
                  values={values}
                  errors={shown}
                  lang={lang}
                  selectedFieldId={selectedFieldId}
                  onChange={setValue}
                  onSelectField={onSelectField}
                />
              </div>
            ))}
            <div className={s.buttons}>
              {onSaveDraft && (
                <button
                  type="button"
                  className={s.btn}
                  onClick={() => {
                    onSaveDraft();
                    setNotice('saved');
                  }}
                >
                  {L.saveDraft}
                </button>
              )}
              <span className={s.spacer} />
              {current > 0 && (
                <button type="button" className={s.btn} onClick={() => onPage(current - 1)}>
                  {L.previous}
                </button>
              )}
              <button type="button" className={mergeClasses(s.btn, s.primary)} onClick={advance}>
                {last ? L.submit : L.next}
              </button>
            </div>
          </>
        )}
      </div>
    </div>
  );
}
