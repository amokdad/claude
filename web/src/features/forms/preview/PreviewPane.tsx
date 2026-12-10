import { useEffect, useState } from 'react';
import { makeStyles, Tab, TabList, Text, ToggleButton, tokens } from '@fluentui/react-components';
import type { Form, ServiceDefinition, Step } from '@/generated/serviceDefinition';
import { dirFor, t, type Lang } from '@/shared/i18n';
import { isVisible, type Values } from '../evaluate';
import { PowerPagesPreview } from './PowerPagesPreview';
import { ModelDrivenPreview } from './ModelDrivenPreview';
import { ApplicantDashboard, type Draft } from './ApplicantDashboard';

const useStyles = makeStyles({
  root: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS, minWidth: 0 },
  bar: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, flexWrap: 'wrap' },
  spacer: { flex: 1 },
  stage: { background: tokens.colorNeutralBackground3, padding: tokens.spacingVerticalS, borderRadius: tokens.borderRadiusLarge, overflow: 'auto' },
  empty: { padding: tokens.spacingVerticalL, color: tokens.colorNeutralForeground3, textAlign: 'center' },
});

export interface PreviewPaneProps {
  definition: ServiceDefinition;
  step: Step;
  form: Form | undefined;
  appLang: Lang;
  selectedFieldId?: string;
  onSelectField?: (id: string) => void;
  onSelectStep: (stepId: string) => void;
}

type View = 'form' | 'dashboard';

export function PreviewPane({ definition, step, form, appLang, selectedFieldId, onSelectField, onSelectStep }: PreviewPaneProps) {
  const s = useStyles();
  const [lang, setLang] = useState<Lang>(appLang);
  const [view, setView] = useState<View>('form');
  const [values, setValues] = useState<Record<string, Values>>({});
  const [pages, setPages] = useState<Record<string, number>>({});
  const [drafts, setDrafts] = useState<Draft[]>([]);
  useEffect(() => setLang(appLang), [appLang]);

  const portal = step.channel !== 'backoffice';
  const formValues = form ? (values[form.id] ?? {}) : {};
  const setFormValues = (v: Values) => form && setValues((p) => ({ ...p, [form.id]: v }));

  const openStep = (stepId: string, page = 0) => {
    const target = definition.journey.steps.find((x) => x.id === stepId);
    if (target?.formId) setPages((p) => ({ ...p, [target.formId!]: page }));
    onSelectStep(stepId);
    setView('form');
  };

  const saveDraft = () => {
    if (!form) return;
    const pageCount = form.wizard ? form.sections.filter((x) => isVisible(x, formValues)).length : 1;
    setDrafts((d) => [
      ...d.filter((x) => x.formId !== form.id),
      { formId: form.id, stepId: step.id, page: pages[form.id] ?? 0, pages: Math.max(1, pageCount), savedAt: new Date() },
    ]);
  };

  return (
    <div className={s.root}>
      <div className={s.bar}>
        <TabList size="small" selectedValue={view} onTabSelect={(_, d) => setView(d.value as View)} aria-label="Preview">
          <Tab value="form">{portal ? 'Power Pages preview' : 'Model-driven form preview'}</Tab>
          <Tab value="dashboard">Applicant dashboard</Tab>
        </TabList>
        <span className={s.spacer} />
        <ToggleButton size="small" checked={lang === 'en'} onClick={() => setLang('en')} aria-label="Preview in English">
          EN
        </ToggleButton>
        <ToggleButton size="small" checked={lang === 'ar'} onClick={() => setLang('ar')} aria-label="Preview in Arabic">
          عربي
        </ToggleButton>
      </div>
      <div className={s.stage} dir={dirFor(lang)} lang={lang} data-testid="preview-stage">
        {view === 'dashboard' ? (
          <ApplicantDashboard
            definition={definition}
            lang={lang}
            drafts={drafts}
            onOpenStep={openStep}
            onDiscardDraft={(formId) => setDrafts((d) => d.filter((x) => x.formId !== formId))}
          />
        ) : !form ? (
          <div className={s.empty}>
            <Text>{t(step.name, lang)} has no form yet.</Text>
          </div>
        ) : portal ? (
          <PowerPagesPreview
            key={form.id}
            definition={definition}
            form={form}
            step={step}
            lang={lang}
            values={formValues}
            page={pages[form.id] ?? 0}
            selectedFieldId={selectedFieldId}
            onValues={setFormValues}
            onPage={(p) => setPages((x) => ({ ...x, [form.id]: p }))}
            onSelectField={onSelectField}
            onSaveDraft={saveDraft}
          />
        ) : (
          <ModelDrivenPreview
            key={form.id}
            definition={definition}
            form={form}
            step={step}
            lang={lang}
            values={formValues}
            selectedFieldId={selectedFieldId}
            onValues={setFormValues}
            onSelectField={onSelectField}
          />
        )}
      </div>
    </div>
  );
}
