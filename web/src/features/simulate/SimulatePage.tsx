import { useEffect, useMemo, useState } from 'react';
import { Badge, makeStyles, MessageBar, MessageBarBody, Text, tokens } from '@fluentui/react-components';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { EmptyState } from '@/shared/States';
import { PlayRegular } from '@fluentui/react-icons';
import { SampleForm } from './SampleForm';
import { TraceTimeline, formatTime } from './TraceTimeline';
import { PathMap } from './PathMap';
import { buildInput, defaultStart, defaultValues, deriveOutcomeChoices, deriveSampleFields, type ScenarioState } from './scenario';
import { runSimulation } from './simulationApi';
import { formatMessage, UI } from './messages';
import type { SimulationResult, TraceEntry } from './types';
import type { PathHighlight } from './pathFlow';

const useStyles = makeStyles({
  layout: {
    display: 'grid',
    gridTemplateColumns: '340px minmax(0, 1fr)',
    gap: tokens.spacingHorizontalL,
    alignItems: 'start',
    '@media (max-width: 900px)': { gridTemplateColumns: 'minmax(0, 1fr)' },
  },
  card: {
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusXLarge,
    boxShadow: tokens.shadow2,
    padding: tokens.spacingHorizontalL,
    background: tokens.colorNeutralBackground1,
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalS,
    minWidth: 0,
  },
  summary: { display: 'flex', flexWrap: 'wrap', gap: tokens.spacingHorizontalM, alignItems: 'center' },
  muted: { color: tokens.colorNeutralForeground3 },
});

/** Step-through simulation of a sample case against the definition. Owned by the Simulate workstream. */
export function SimulatePage() {
  const s = useStyles();
  const { definition, lang } = useDefinition();
  const L = (x: { en: string; ar: string }) => x[lang];
  const fields = useMemo(() => deriveSampleFields(definition), [definition]);
  const choices = useMemo(() => deriveOutcomeChoices(definition), [definition]);

  const [state, setState] = useState<ScenarioState>(() => ({
    values: defaultValues(fields),
    applicantName: 'Mariam Haddad',
    outcomes: {},
    startAt: defaultStart(),
    defaultStepDuration: 'P1D',
    durations: {},
    outOfOffice: [],
    workload: {},
  }));
  // Keep entered values when the definition changes; add defaults for new inputs.
  useEffect(() => {
    setState((prev) => ({ ...prev, values: { ...defaultValues(fields), ...pick(prev.values, fields.map((f) => f.path)) } }));
  }, [fields]);

  const [result, setResult] = useState<SimulationResult>();
  const [error, setError] = useState<string>();
  const [running, setRunning] = useState(false);
  const [selected, setSelected] = useState<TraceEntry>();

  const run = async () => {
    setRunning(true);
    setError(undefined);
    try {
      const r = await runSimulation(definition, buildInput(state));
      setResult(r);
      setSelected(undefined);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setRunning(false);
    }
  };

  const highlight = useMemo<PathHighlight>(
    () => ({
      stepIds: result?.path.stepIds ?? [],
      transitionIds: result?.path.transitionIds ?? [],
      jumps: (result?.trace ?? []).flatMap((e) =>
        e.next.filter((n) => !n.transitionId && e.stepId).map((n) => [e.stepId!, n.toStepId] as [string, string]),
      ),
      selectedStepId: selected?.stepId ?? undefined,
    }),
    [result, selected],
  );

  const status = result ? UI.status[result.status] ?? { en: result.status, ar: result.status } : undefined;
  const stepCount = result?.trace.filter((e) => e.kind !== 'cancel').length ?? 0;

  return (
    <>
      <PageHeader title={L(UI.title)} subtitle={L(UI.subtitle)} />
      <div className={s.layout}>
        <section className={s.card} aria-label={L(UI.sample)}>
          <SampleForm
            definition={definition}
            lang={lang}
            fields={fields}
            choices={choices}
            state={state}
            onChange={setState}
            onRun={run}
            running={running}
          />
        </section>
        <section className={s.card} aria-label={L(UI.path)}>
          {error && (
            <MessageBar intent="error">
              <MessageBarBody>
                {error}
                <br />
                {L(UI.apiDown)}
              </MessageBarBody>
            </MessageBar>
          )}
          {!result && !error && (
            <EmptyState icon={<PlayRegular />} title={lang === 'ar' ? 'لم تبدأ المحاكاة بعد' : 'No run yet'}>
              {L(UI.empty)}
            </EmptyState>
          )}
          {result && status && (
            <>
              <div className={s.summary}>
                <Text weight="semibold" size={400}>
                  {L(UI.path)} · {stepCount} {L(UI.steps)}
                </Text>
                <Badge color={result.status === 'completed' ? (result.endResult === 'success' ? 'success' : 'danger') : 'warning'}>
                  {L(status)}
                  {result.endResult ? ` · ${result.endResult}` : ''}
                </Badge>
                <Text>
                  {result.workingDays} {L(UI.workingDays)}
                </Text>
                <Text>
                  {L(UI.totalFee)}: {result.totalFee.toLocaleString(lang === 'ar' ? 'ar-AE' : 'en-US')} {result.currency ?? ''}
                </Text>
                {result.serviceSla && (
                  <Badge appearance="tint" color={result.serviceSla.breached ? 'danger' : 'success'}>
                    {L(UI.serviceSla)} · {L(UI.due)} {formatTime(result.serviceSla.dueAt, lang)} ·{' '}
                    {result.serviceSla.breached ? L(UI.breached) : L(UI.onTime)}
                  </Badge>
                )}
              </div>
              {result.warnings.length > 0 && (
                <MessageBar intent="warning">
                  <MessageBarBody>
                    {result.warnings.map((w, i) => (
                      <div key={i}>{formatMessage(w, lang)}</div>
                    ))}
                  </MessageBarBody>
                </MessageBar>
              )}
              <PathMap definition={definition} lang={lang} highlight={highlight} />
              <TraceTimeline trace={result.trace} lang={lang} selectedSeq={selected?.seq} onSelect={setSelected} />
            </>
          )}
        </section>
      </div>
    </>
  );
}

function pick(values: Record<string, unknown>, keys: string[]): Record<string, unknown> {
  return Object.fromEntries(Object.entries(values).filter(([k]) => keys.includes(k)));
}
