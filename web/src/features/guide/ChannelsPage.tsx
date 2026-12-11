import { useState } from 'react';
import { makeStyles, Text, tokens } from '@fluentui/react-components';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { SummaryTable } from '@/shared/SummaryTable';
import { t } from '@/shared/i18n';
import { ChosenSite } from '@/features/settings/ChosenSite';
import { PreviewPane } from '@/features/forms/preview/PreviewPane';

const useStyles = makeStyles({
  grid: {
    display: 'grid',
    gridTemplateColumns: 'repeat(auto-fit, minmax(520px, 1fr))',
    gap: tokens.spacingHorizontalL,
    alignItems: 'start',
    '@media (max-width: 1200px)': { gridTemplateColumns: 'minmax(0, 1fr)' },
  },
  card: {
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalM,
    padding: tokens.spacingHorizontalL,
    background: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusXLarge,
    boxShadow: tokens.shadow2,
    minWidth: 0,
  },
  h2: { margin: 0 },
  muted: { color: tokens.colorNeutralForeground3 },
});

/**
 * Wizard step "Portal and back office": what each audience actually gets, with the live
 * Power Pages and model-driven previews from the Forms designer.
 */
export function ChannelsPage() {
  const s = useStyles();
  const { definition: d, lang } = useDefinition();
  const ar = lang === 'ar';
  const L = (en: string, arText: string) => (ar ? arText : en);
  const roles = new Map((d.org?.roles ?? []).map((r) => [r.id, r]));
  const forms = new Map((d.forms ?? []).map((f) => [f.id, f]));
  const human = d.journey.steps.filter((x) => ['start', 'task', 'approval', 'payment'].includes(x.type));
  const portalSteps = human.filter((x) => x.channel === 'portal');
  const boSteps = human.filter((x) => x.channel === 'backoffice');
  const [portalStepId, setPortalStepId] = useState(portalSteps[0]?.id);
  const [boStepId, setBoStepId] = useState(boSteps[0]?.id);
  const portalStep = d.journey.steps.find((x) => x.id === portalStepId) ?? portalSteps[0];
  const boStep = d.journey.steps.find((x) => x.id === boStepId) ?? boSteps[0];
  const external = (d.org?.roles ?? []).filter((r) => r.audience === 'external');
  const statuses = d.journey.statusModel ?? [];

  const stepRows = (list: typeof human) =>
    list.map((x) => [
      t(x.name, lang),
      x.actorRoleId ? t(roles.get(x.actorRoleId)?.name, lang) || x.actorRoleId : undefined,
      x.formId ? t(forms.get(x.formId)?.name, lang) || x.formId : undefined,
      x.status ? t(statuses.find((st) => st.id === x.status)?.label, lang) || x.status : undefined,
    ]);
  const cols = [L('Step', 'الخطوة'), L('Role', 'الدور'), L('Form', 'النموذج'), L('Status', 'الحالة')];

  return (
    <>
      <PageHeader
        title={L('Portal and back office', 'البوابة والمكتب الخلفي')}
        subtitle={L(
          'What applicants get on Power Pages and what staff get in the Dynamics 365 app. Fix gaps on the Journey, Forms and Org pages.',
          'ما يحصل عليه مقدم الطلب في Power Pages وما يحصل عليه الموظف في تطبيق Dynamics 365. أصلح النواقص في صفحات الرحلة والنماذج والهيكل.',
        )}
      />
      <div className={s.grid}>
        <section className={s.card} aria-label={L('Portal', 'البوابة')}>
          <Text as="h2" size={500} weight="semibold" className={s.h2}>
            {L('Applicant portal (Power Pages)', 'بوابة مقدم الطلب (Power Pages)')}
          </Text>
          {portalSteps.length > 0 && <ChosenSite lang={lang} />}
          <SummaryTable columns={cols} rows={stepRows(portalSteps)} />
          <SummaryTable
            columns={[L('Applicant role', 'دور مقدم الطلب'), L('Web roles', 'أدوار الويب'), L('Table permissions', 'صلاحيات الجداول')]}
            rows={external.map((r) => [t(r.name, lang), r.webRoles?.join(', '), r.tablePermissions?.map((p) => `${p.table} (${p.scope})`).join(', ')])}
          />
          <Text size={200} className={s.muted}>
            {L('Statuses the applicant sees: ', 'الحالات التي يراها مقدم الطلب: ')}
            {statuses
              .filter((x) => x.visibleToApplicant)
              .map((x) => t(x.label, lang))
              .join(' · ') || '—'}
          </Text>
          {portalStep && (
            <PreviewPane
              definition={d}
              step={portalStep}
              form={portalStep.formId ? forms.get(portalStep.formId) : undefined}
              appLang={lang}
              onSelectStep={setPortalStepId}
            />
          )}
        </section>
        <section className={s.card} aria-label={L('Back office', 'المكتب الخلفي')}>
          <Text as="h2" size={500} weight="semibold" className={s.h2}>
            {L('Back office (Dynamics 365)', 'المكتب الخلفي (Dynamics 365)')}
          </Text>
          <SummaryTable columns={cols} rows={stepRows(boSteps)} />
          <SummaryTable
            columns={[L('Team', 'الفريق'), L('Queue', 'طابور'), L('Members', 'الأعضاء')]}
            rows={(d.org?.teams ?? []).map((tm) => [tm.name, tm.hasQueue ? L('Yes', 'نعم') : L('No', 'لا'), tm.memberUserIds?.length ?? 0])}
          />
          {boStep && (
            <PreviewPane
              definition={d}
              step={boStep}
              form={boStep.formId ? forms.get(boStep.formId) : undefined}
              appLang={lang}
              onSelectStep={setBoStepId}
            />
          )}
        </section>
      </div>
    </>
  );
}
