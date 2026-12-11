import { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router';
import { Badge, makeStyles, mergeClasses, MessageBar, MessageBarBody, Tab, TabList, Text, tokens } from '@fluentui/react-components';
import { PageHeader } from '@/shared/PageHeader';
import { t } from '@/shared/i18n';
import { describeDuration, describeStrategy, ruleIssues, ruleSteps, slaPolicy, strategy } from './model';
import { SlaPanel } from './SlaPanel';
import { AssignmentPanel } from './AssignmentPanel';
import { NotificationsPanel, PaymentPanel, VisibilityPanel } from './StepPanels';
import { CalendarsPanel, DelegationPanel, FeesPanel, TemplatesPanel } from './LibraryPanels';
import { useRules } from './ui';
import { VariablesPanel } from './VariablesPanel';

const useStyles = makeStyles({
  layout: { display: 'grid', gridTemplateColumns: 'minmax(200px, 260px) 1fr', gap: tokens.spacingHorizontalL, alignItems: 'start' },
  list: { listStyle: 'none', margin: 0, padding: 0, display: 'flex', flexDirection: 'column', gap: '2px', borderInlineEndWidth: '1px', borderInlineEndStyle: 'solid', borderInlineEndColor: tokens.colorNeutralStroke2, paddingInlineEnd: tokens.spacingHorizontalS },
  item: {
    display: 'flex',
    flexDirection: 'column',
    alignItems: 'stretch',
    gap: '2px',
    width: '100%',
    textAlign: 'start',
    padding: `${tokens.spacingVerticalS} ${tokens.spacingHorizontalM}`,
    border: 'none',
    borderRadius: tokens.borderRadiusMedium,
    background: 'transparent',
    color: tokens.colorNeutralForeground1,
    cursor: 'pointer',
    ':hover': { background: tokens.colorNeutralBackground1Hover },
  },
  itemOn: { background: tokens.colorBrandBackground2 },
  itemTop: { display: 'flex', justifyContent: 'space-between', gap: tokens.spacingHorizontalS },
  itemSub: { fontSize: tokens.fontSizeBase100, color: tokens.colorNeutralForeground3 },
  detail: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalM, minWidth: 0 },
  stack: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalM },
});

type View = 'steps' | 'variables' | 'calendars' | 'fees' | 'templates' | 'delegation';
type StepTab = 'sla' | 'assign' | 'notif' | 'vis' | 'pay';

/** Rules & SLA tab: per-step rules plus the shared calendars, fees, templates and delegation. */
export function RulesSlaPage() {
  const { def, lang, L } = useRules();
  const s = useStyles();
  const [params, setParams] = useSearchParams();
  const steps = ruleSteps(def);
  const view = (params.get('view') as View) || 'steps';
  const stepId = params.get('step') && steps.some((x) => x.id === params.get('step')) ? params.get('step')! : steps[0]?.id;
  const step = steps.find((x) => x.id === stepId);
  const [stepTab, setStepTab] = useState<StepTab>('sla');
  const issues = useMemo(() => ruleIssues(def), [def]);

  const go = (patch: Record<string, string>) =>
    setParams(
      (p) => {
        const n = new URLSearchParams(p);
        for (const [k, v] of Object.entries(patch)) n.set(k, v);
        return n;
      },
      { replace: true },
    );

  return (
    <>
      <PageHeader
        title={L('title')}
        subtitle={L('subtitle')}
        actions={
          issues.length ? (
            <Badge color="warning" appearance="tint">{`${issues.length} ${L('issues')}`}</Badge>
          ) : (
            <Badge color="success" appearance="tint">
              {L('allGood')}
            </Badge>
          )
        }
      />
      <TabList selectedValue={view} onTabSelect={(_, d) => go({ view: String(d.value) })} aria-label={L('title')}>
        <Tab value="steps">{L('perStep')}</Tab>
        <Tab value="variables">{L('variables')}</Tab>
        <Tab value="calendars">{L('calendars')}</Tab>
        <Tab value="fees">{L('fees')}</Tab>
        <Tab value="templates">{L('templates')}</Tab>
        <Tab value="delegation">{L('delegation')}</Tab>
      </TabList>

      {issues.length > 0 && (
        <MessageBar intent="warning">
          <MessageBarBody>
            <ul style={{ margin: 0, paddingInlineStart: 16 }}>
              {issues.slice(0, 6).map((i, n) => (
                <li key={n}>{i.stepId ? `${i.stepId}: ${i.message}` : i.message}</li>
              ))}
              {issues.length > 6 && <li>…</li>}
            </ul>
          </MessageBarBody>
        </MessageBar>
      )}

      {view === 'steps' && (
        <div className={s.layout}>
          <nav aria-label={L('steps')}>
            <ul className={s.list}>
              {steps.map((st) => {
                const policy = slaPolicy(def, st.slaPolicyId);
                return (
                  <li key={st.id}>
                    <button type="button" className={mergeClasses(s.item, st.id === stepId && s.itemOn)} aria-current={st.id === stepId ? 'true' : undefined} onClick={() => go({ step: st.id })}>
                      <span className={s.itemTop}>
                        <Text weight="semibold">{t(st.name, lang)}</Text>
                        <Badge size="small" appearance={policy ? 'filled' : 'outline'} color={policy ? 'brand' : 'informative'}>
                          {policy ? describeDuration(policy.target) : L('noSla')}
                        </Badge>
                      </span>
                      <span className={s.itemSub}>{st.type === 'approval' ? def.approvalPolicies?.find((p) => p.id === st.approvalPolicyId)?.name ?? st.approvalPolicyId ?? '—' : describeStrategy(def, strategy(def, st.assignmentStrategyId))}</span>
                    </button>
                  </li>
                );
              })}
            </ul>
          </nav>
          {step && (
            <div className={s.detail}>
              <TabList selectedValue={stepTab} onTabSelect={(_, d) => setStepTab(d.value as StepTab)} aria-label={t(step.name, lang)} size="small">
                <Tab value="sla">{L('slaTab')}</Tab>
                <Tab value="assign">{L('assignTab')}</Tab>
                <Tab value="notif">{L('notifTab')}</Tab>
                <Tab value="vis">{L('visTab')}</Tab>
                {step.type === 'payment' && <Tab value="pay">{L('payTab')}</Tab>}
              </TabList>
              {stepTab === 'sla' && <SlaPanel step={step} />}
              {stepTab === 'assign' && <AssignmentPanel step={step} />}
              {stepTab === 'notif' && <NotificationsPanel step={step} />}
              {stepTab === 'vis' && <VisibilityPanel step={step} />}
              {stepTab === 'pay' && <PaymentPanel step={step} />}
            </div>
          )}
        </div>
      )}
      {view === 'variables' && (
        <div className={s.stack}>
          <VariablesPanel />
        </div>
      )}
      {view === 'calendars' && (
        <div className={s.stack}>
          <CalendarsPanel />
        </div>
      )}
      {view === 'fees' && (
        <div className={s.stack}>
          <FeesPanel />
        </div>
      )}
      {view === 'templates' && (
        <div className={s.stack}>
          <TemplatesPanel />
        </div>
      )}
      {view === 'delegation' && (
        <div className={s.stack}>
          <DelegationPanel />
        </div>
      )}
    </>
  );
}
