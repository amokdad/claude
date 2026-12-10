import {
  Accordion,
  AccordionHeader,
  AccordionItem,
  AccordionPanel,
  Button,
  Checkbox,
  Combobox,
  Dropdown,
  Field,
  Input,
  makeStyles,
  Option,
  Switch,
  Text,
  tokens,
} from '@fluentui/react-components';
import { AddRegular, DismissRegular, PlayRegular } from '@fluentui/react-icons';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import { humanSteps, type OutcomeChoice, type SampleField, type ScenarioState } from './scenario';
import { UI } from './messages';

const useStyles = makeStyles({
  root: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS },
  row: { display: 'flex', gap: tokens.spacingHorizontalXS, alignItems: 'center' },
  grow: { flex: 1, minWidth: 0 },
  hint: { color: tokens.colorNeutralForeground3 },
  user: { display: 'grid', gridTemplateColumns: 'minmax(0,1fr) auto 72px', gap: tokens.spacingHorizontalS, alignItems: 'center' },
  run: { width: '100%' },
});

const DURATIONS = ['PT2H', 'PT4H', 'P1D', 'P2D', 'P3D', 'P5D'];

interface Props {
  definition: ServiceDefinition;
  lang: Lang;
  fields: SampleField[];
  choices: OutcomeChoice[];
  state: ScenarioState;
  onChange: (s: ScenarioState) => void;
  onRun: () => void;
  running: boolean;
}

export function SampleForm({ definition, lang, fields, choices, state, onChange, onRun, running }: Props) {
  const s = useStyles();
  const L = (x: { en: string; ar: string }) => x[lang];
  const setValue = (path: string, v: unknown) => onChange({ ...state, values: { ...state.values, [path]: v } });
  const setVisits = (stepId: string, list: string[]) => onChange({ ...state, outcomes: { ...state.outcomes, [stepId]: list } });

  return (
    <div className={s.root}>
      <Text weight="semibold" size={400}>{L(UI.sample)}</Text>
      <Field label={L(UI.applicant)}>
        <Input value={state.applicantName} onChange={(_, d) => onChange({ ...state, applicantName: d.value })} />
      </Field>
      {fields.map((f) => (
        <SampleInput key={f.path} field={f} lang={lang} value={state.values[f.path]} onChange={(v) => setValue(f.path, v)} />
      ))}

      <Accordion multiple collapsible defaultOpenItems={['outcomes']}>
        <AccordionItem value="outcomes">
          <AccordionHeader>{L(UI.outcomes)}</AccordionHeader>
          <AccordionPanel>
            <Text size={200} className={s.hint}>{L(UI.outcomesHint)}</Text>
            {choices.map((c) => {
              const visits = state.outcomes[c.stepId]?.length ? state.outcomes[c.stepId] : [''];
              return (
                <Field key={c.stepId} label={t(c.name, lang)}>
                  {visits.map((v, i) => (
                    <div key={i} className={s.row}>
                      <Dropdown
                        className={s.grow}
                        aria-label={`${t(c.name, lang)} ${L(UI.visit)} ${i + 1}`}
                        value={v ? t(c.options.find((o) => o.id === v)?.label, lang) || v : `${L(UI.defaultOutcome)} (${t(c.options.find((o) => o.id === c.defaultId)?.label, lang)})`}
                        selectedOptions={[v]}
                        onOptionSelect={(_, d) => {
                          const next = [...visits];
                          next[i] = d.optionValue ?? '';
                          setVisits(c.stepId, next);
                        }}
                      >
                        <Option value="">{`${L(UI.defaultOutcome)} (${t(c.options.find((o) => o.id === c.defaultId)?.label, lang)})`}</Option>
                        {c.options.map((o) => (
                          <Option key={o.id} value={o.id}>{t(o.label, lang)}</Option>
                        ))}
                      </Dropdown>
                      {visits.length > 1 && (
                        <Button
                          appearance="subtle"
                          icon={<DismissRegular />}
                          aria-label="Remove visit"
                          onClick={() => setVisits(c.stepId, visits.filter((_, j) => j !== i))}
                        />
                      )}
                    </div>
                  ))}
                  <Button size="small" appearance="transparent" icon={<AddRegular />} onClick={() => setVisits(c.stepId, [...visits, ''])}>
                    {L(UI.addVisit)} {visits.length + 1}
                  </Button>
                </Field>
              );
            })}
          </AccordionPanel>
        </AccordionItem>

        <AccordionItem value="timing">
          <AccordionHeader>{L(UI.timing)}</AccordionHeader>
          <AccordionPanel>
            <Field label={L(UI.startAt)}>
              <Input type="datetime-local" value={state.startAt} onChange={(_, d) => onChange({ ...state, startAt: d.value })} />
            </Field>
            <Field label={L(UI.stepDuration)}>
              <Dropdown
                value={state.defaultStepDuration}
                selectedOptions={[state.defaultStepDuration]}
                onOptionSelect={(_, d) => onChange({ ...state, defaultStepDuration: d.optionValue ?? 'P1D' })}
              >
                {DURATIONS.map((d) => (
                  <Option key={d} value={d}>{d}</Option>
                ))}
              </Dropdown>
            </Field>
            <Text size={200} className={s.hint}>{L(UI.durations)}</Text>
            {humanSteps(definition).map((st) => (
              <Field key={st.id} label={t(st.name, lang)} orientation="horizontal">
                <Input
                  placeholder={state.defaultStepDuration}
                  value={state.durations[st.id] ?? ''}
                  onChange={(_, d) => onChange({ ...state, durations: { ...state.durations, [st.id]: d.value } })}
                />
              </Field>
            ))}
            <Text size={200} weight="semibold">{L(UI.outOfOffice)} · {L(UI.openCases)}</Text>
            {(definition.org?.users ?? []).map((u) => (
              <div key={u.id} className={s.user}>
                <Text size={200} truncate>{u.name}{u.outOfOffice ? ` (${L(UI.outOfOffice)} → ${u.outOfOffice.until ?? ''})` : ''}</Text>
                <Checkbox
                  aria-label={`${u.name} ${L(UI.outOfOffice)}`}
                  checked={state.outOfOffice.includes(u.id)}
                  onChange={(_, d) =>
                    onChange({ ...state, outOfOffice: d.checked ? [...state.outOfOffice, u.id] : state.outOfOffice.filter((x) => x !== u.id) })
                  }
                />
                <Input
                  type="number"
                  size="small"
                  aria-label={`${u.name} ${L(UI.openCases)}`}
                  value={String(state.workload[u.id] ?? 0)}
                  onChange={(_, d) => onChange({ ...state, workload: { ...state.workload, [u.id]: Number(d.value) || 0 } })}
                />
              </div>
            ))}
          </AccordionPanel>
        </AccordionItem>
      </Accordion>

      <Button appearance="primary" icon={<PlayRegular />} className={s.run} onClick={onRun} disabled={running}>
        {running ? L(UI.running) : L(UI.run)}
      </Button>
    </div>
  );
}

function SampleInput({ field, lang, value, onChange }: { field: SampleField; lang: Lang; value: unknown; onChange: (v: unknown) => void }) {
  const label = t(field.label, lang);
  const hint = field.usedBy.join(', ');
  if (field.kind === 'boolean')
    return (
      <Field label={label} hint={hint}>
        <Switch checked={value === true} onChange={(_, d) => onChange(d.checked)} />
      </Field>
    );
  if (field.kind === 'choice') {
    const selected = field.options.find((o) => o.value === value);
    const numeric = field.options.length > 0 && field.options.every((o) => typeof o.value === 'number');
    return (
      <Field label={label} hint={hint}>
        <Combobox
          freeform
          aria-label={label}
          value={selected ? t(selected.label, lang) : value === undefined ? '' : String(value)}
          selectedOptions={selected ? [String(selected.value)] : []}
          onOptionSelect={(_, d) => {
            const opt = field.options.find((o) => String(o.value) === d.optionValue);
            onChange(opt ? opt.value : d.optionValue);
          }}
          onChange={(e) => {
            const raw = e.target.value;
            onChange(numeric && raw.trim() !== '' && !Number.isNaN(Number(raw)) ? Number(raw) : raw);
          }}
        >
          {field.options.map((o) => (
            <Option key={String(o.value)} value={String(o.value)}>{t(o.label, lang)}</Option>
          ))}
        </Combobox>
      </Field>
    );
  }
  return (
    <Field label={label} hint={hint}>
      <Input
        aria-label={label}
        type={field.kind === 'number' ? 'number' : 'text'}
        value={value === undefined || value === null ? '' : String(value)}
        onChange={(_, d) => onChange(field.kind === 'number' ? (d.value === '' ? undefined : Number(d.value)) : d.value)}
      />
    </Field>
  );
}
