import type { ReactNode } from 'react';
import { Field, Input, makeStyles, Select, Text, tokens } from '@fluentui/react-components';
import type { LocalizedText } from '@/generated/serviceDefinition';
import type { Lang } from '@/shared/i18n';
import { L } from './labels';

export const useInspectorStyles = makeStyles({
  section: {
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalS,
    paddingBlock: tokens.spacingVerticalS,
    borderBlockStartWidth: '1px',
    borderBlockStartStyle: 'solid',
    borderBlockStartColor: tokens.colorNeutralStroke2,
  },
  row: { display: 'flex', gap: tokens.spacingHorizontalS, alignItems: 'end', flexWrap: 'wrap' },
  grow: { flex: '1 1 100px', minWidth: '0' },
  card: {
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalXS,
    padding: tokens.spacingHorizontalS,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusMedium,
  },
  hint: { color: tokens.colorNeutralForeground3 },
});

export function Section({ title, children, actions }: { title: string; children: ReactNode; actions?: ReactNode }) {
  const s = useInspectorStyles();
  return (
    <section className={s.section} aria-label={title}>
      <div className={s.row}>
        <Text weight="semibold" className={s.grow}>
          {title}
        </Text>
        {actions}
      </div>
      {children}
    </section>
  );
}

/** English + Arabic text inputs for one LocalizedText value. */
export function LocalizedInput({
  label,
  value,
  onChange,
  lang,
  required,
}: {
  label: string;
  value: LocalizedText | undefined;
  onChange: (v: LocalizedText | undefined) => void;
  lang: Lang;
  required?: boolean;
}) {
  const s = useInspectorStyles();
  const set = (patch: Partial<LocalizedText>) => {
    const next = { en: value?.en ?? '', ...(value?.ar ? { ar: value.ar } : {}), ...patch };
    if (!next.ar) delete next.ar;
    onChange(!required && !next.en && !next.ar ? undefined : next);
  };
  return (
    <div className={s.row}>
      <Field className={s.grow} label={`${label} (EN)`} size="small" required={required}>
        <Input size="small" value={value?.en ?? ''} onChange={(_, d) => set({ en: d.value })} />
      </Field>
      <Field className={s.grow} label={`${label} (${L('AR', 'ع', lang)})`} size="small">
        <Input size="small" dir="rtl" lang="ar" value={value?.ar ?? ''} onChange={(_, d) => set({ ar: d.value })} />
      </Field>
    </div>
  );
}

/** Native select with an optional empty choice; empty string maps to undefined. */
export function PickField({
  label,
  value,
  options,
  onChange,
  emptyLabel,
  className,
}: {
  label: string;
  value: string | undefined;
  options: { value: string; label: string }[];
  onChange: (v: string | undefined) => void;
  emptyLabel?: string;
  className?: string;
}) {
  const known = !value || options.some((o) => o.value === value);
  return (
    <Field label={label} size="small" className={className}>
      <Select size="small" value={value ?? ''} onChange={(_, d) => onChange(d.value === '' ? undefined : d.value)}>
        {emptyLabel !== undefined && <option value="">{emptyLabel}</option>}
        {!known && <option value={value}>{value} (?)</option>}
        {options.map((o) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </Select>
    </Field>
  );
}

export function NumberField({
  label,
  value,
  onChange,
  min,
  max,
  className,
}: {
  label: string;
  value: number | undefined;
  onChange: (v: number | undefined) => void;
  min?: number;
  max?: number;
  className?: string;
}) {
  return (
    <Field label={label} size="small" className={className}>
      <Input
        size="small"
        type="number"
        min={min}
        max={max}
        value={value === undefined ? '' : String(value)}
        onChange={(_, d) => onChange(d.value === '' ? undefined : Number(d.value))}
      />
    </Field>
  );
}

export function TextField({
  label,
  value,
  onChange,
  placeholder,
  className,
  onBlur,
}: {
  label: string;
  value: string | undefined;
  onChange: (v: string | undefined) => void;
  placeholder?: string;
  className?: string;
  onBlur?: () => void;
}) {
  return (
    <Field label={label} size="small" className={className}>
      <Input size="small" placeholder={placeholder} value={value ?? ''} onBlur={onBlur} onChange={(_, d) => onChange(d.value === '' ? undefined : d.value)} />
    </Field>
  );
}
