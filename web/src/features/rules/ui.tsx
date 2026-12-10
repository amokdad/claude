import type { ReactNode } from 'react';
import { Button, Card, Field, Input, Label, makeStyles, mergeClasses, Select, Tag, TagGroup, Text, Textarea, tokens } from '@fluentui/react-components';
import { DismissRegular } from '@fluentui/react-icons';
import type { LocalizedText } from '@/generated/serviceDefinition';
import { useDefinition } from '@/state/DefinitionContext';
import { formatDuration, parseDuration } from './model';
import { label, type StringKey } from './strings';

/** Shared editor state plus a bound label helper for the current language. */
export function useRules() {
  const { definition, update, lang } = useDefinition();
  return { def: definition, update, lang, L: (k: StringKey) => label(k, lang) };
}

export const useUiStyles = makeStyles({
  card: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS, padding: tokens.spacingHorizontalM },
  cardHead: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, flexWrap: 'wrap' },
  row: { display: 'flex', alignItems: 'flex-end', gap: tokens.spacingHorizontalM, flexWrap: 'wrap' },
  muted: { color: tokens.colorNeutralForeground3 },
  small: { fontSize: tokens.fontSizeBase200 },
  grow: { flexGrow: 1 },
  narrow: { width: '110px' },
  medium: { minWidth: '200px' },
  pair: { display: 'grid', gridTemplateColumns: '1fr 1fr', gap: tokens.spacingHorizontalS },
});

export function Section({ title, actions, children }: { title: string; actions?: ReactNode; children: ReactNode }) {
  const s = useUiStyles();
  return (
    <Card className={s.card} role="region" aria-label={title}>
      <div className={s.cardHead}>
        <Text as="h3" weight="semibold" size={400}>
          {title}
        </Text>
        <span className={s.grow} />
        {actions}
      </div>
      {children}
    </Card>
  );
}

export function Muted({ children }: { children: ReactNode }) {
  const s = useUiStyles();
  return <Text className={mergeClasses(s.muted, s.small)}>{children}</Text>;
}

/** English + Arabic inputs side by side; Arabic is always typed right to left. */
export function LocalizedInput({ label: lbl, value, onChange, multiline }: { label: string; value: LocalizedText | undefined; onChange: (v: LocalizedText) => void; multiline?: boolean }) {
  const s = useUiStyles();
  const v = value ?? { en: '' };
  const Ctl = multiline ? Textarea : Input;
  return (
    <div className={s.pair}>
      <Field label={`${lbl} (EN)`}>
        <Ctl dir="ltr" value={v.en} onChange={(_, d) => onChange({ ...v, en: d.value })} />
      </Field>
      <Field label={`${lbl} (AR)`}>
        <Ctl dir="rtl" lang="ar" value={v.ar ?? ''} onChange={(_, d) => onChange({ ...v, ar: d.value })} />
      </Field>
    </div>
  );
}

/** Days + hours editor for ISO 8601 durations (P3D, PT4H, P1DT2H). */
export function DurationInput({ label: lbl, value, onChange }: { label: string; value: string | undefined; onChange: (iso: string) => void }) {
  const s = useUiStyles();
  const { L } = useRules();
  const p = parseDuration(value) ?? { days: 0, hours: 0, minutes: 0 };
  const set = (patch: Partial<typeof p>) => onChange(formatDuration({ ...p, ...patch }));
  const num = (x: string) => Math.max(0, Math.floor(Number(x) || 0));
  return (
    <fieldset style={{ border: 0, padding: 0, margin: 0 }} aria-label={lbl}>
      <div className={s.row}>
        <Field label={`${lbl} · ${L('days')}`} className={s.narrow}>
          <Input type="number" min={0} value={String(p.days)} onChange={(_, d) => set({ days: num(d.value) })} />
        </Field>
        <Field label={L('hours')} className={s.narrow}>
          <Input type="number" min={0} max={23} value={String(p.hours)} onChange={(_, d) => set({ hours: num(d.value) })} />
        </Field>
      </div>
    </fieldset>
  );
}

/** Native select bound to an id; empty string maps to undefined. */
export function IdSelect({
  label: lbl,
  value,
  options,
  onChange,
  emptyLabel,
  className,
}: {
  label: string;
  value: string | undefined;
  options: { id: string; text: string }[];
  onChange: (id: string | undefined) => void;
  emptyLabel?: string;
  className?: string;
}) {
  return (
    <Field label={lbl} className={className}>
      <Select value={value ?? ''} onChange={(_, d) => onChange(d.value || undefined)}>
        {emptyLabel !== undefined && <option value="">{emptyLabel}</option>}
        {value && !options.some((o) => o.id === value) && <option value={value}>{value} (missing)</option>}
        {options.map((o) => (
          <option key={o.id} value={o.id}>
            {o.text}
          </option>
        ))}
      </Select>
    </Field>
  );
}

/** Ordered action ids as removable tags plus an "add" select of existing actions. */
export function ActionIdsEditor({ ids, onChange, extra }: { ids: string[]; onChange: (ids: string[]) => void; extra?: ReactNode }) {
  const { def, L } = useRules();
  const s = useUiStyles();
  const all = def.actions ?? [];
  const text = (id: string) => all.find((a) => a.id === id)?.name ?? id;
  return (
    <div className={s.row}>
      {ids.length > 0 && (
        <TagGroup aria-label={L('actions')} onDismiss={(_, d) => onChange(ids.filter((_, i) => String(i) !== d.value))}>
          {ids.map((id, i) => (
            <Tag key={`${id}-${i}`} value={String(i)} dismissible dismissIcon={{ 'aria-label': `${L('remove')} ${text(id)}` }} appearance={all.some((a) => a.id === id) ? 'filled' : 'outline'}>
              {text(id)}
            </Tag>
          ))}
        </TagGroup>
      )}
      <Select
        aria-label={L('chooseAction')}
        value=""
        onChange={(_, d) => d.value && onChange([...ids, d.value])}
        size="small"
      >
        <option value="">{L('chooseAction')}</option>
        {all.map((a) => (
          <option key={a.id} value={a.id}>
            {a.name ?? a.id} · {a.type}
          </option>
        ))}
      </Select>
      {extra}
    </div>
  );
}

export function RemoveButton({ onClick, what }: { onClick: () => void; what: string }) {
  const { L } = useRules();
  return <Button appearance="subtle" size="small" icon={<DismissRegular />} aria-label={`${L('remove')} ${what}`} onClick={onClick} />;
}

/** Labelled group of checkboxes. (Fluent Field would label every checkbox with the group label.) */
export function CheckGroup({ label: lbl, children }: { label: string; children: ReactNode }) {
  const s = useUiStyles();
  return (
    <div role="group" aria-label={lbl}>
      <Label>{lbl}</Label>
      <div className={s.row}>{children}</div>
    </div>
  );
}
