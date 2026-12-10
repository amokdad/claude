import { useId } from 'react';
import { Button, Input, makeStyles, Select, Text, tokens } from '@fluentui/react-components';
import { AddRegular, DismissRegular } from '@fluentui/react-icons';
import type { Condition, ConditionOperator, Field } from '@/generated/serviceDefinition';
import { describeCondition } from './evaluate';

const OPERATORS: { value: ConditionOperator; label: string }[] = [
  { value: 'eq', label: 'equals' },
  { value: 'ne', label: 'does not equal' },
  { value: 'gt', label: 'greater than' },
  { value: 'ge', label: 'at least' },
  { value: 'lt', label: 'less than' },
  { value: 'le', label: 'at most' },
  { value: 'in', label: 'is one of' },
  { value: 'contains', label: 'contains' },
  { value: 'isEmpty', label: 'is empty' },
  { value: 'isNotEmpty', label: 'has a value' },
];

const NO_RIGHT: ConditionOperator[] = ['isEmpty', 'isNotEmpty'];

/** Parses what the designer typed into a JSON literal: true/false, numbers, comma lists for `in`. */
export function parseLiteral(text: string, operator?: ConditionOperator): unknown {
  const one = (s: string): unknown => {
    const v = s.trim();
    if (v === 'true') return true;
    if (v === 'false') return false;
    if (v !== '' && !Number.isNaN(Number(v))) return Number(v);
    return v;
  };
  return operator === 'in' ? text.split(',').map(one) : one(text);
}

export function formatLiteral(v: unknown): string {
  if (Array.isArray(v)) return v.map(String).join(', ');
  return v == null ? '' : String(v);
}

/** The simple editor handles one compare or a flat and/or group of compares; anything else is shown read-only. */
export function isSimple(c: Condition | undefined): boolean {
  if (!c) return true;
  if (c.op === 'compare') return true;
  return (c.op === 'and' || c.op === 'or') && (c.conditions ?? []).every((x) => x.op === 'compare');
}

const leaves = (c: Condition | undefined): Condition[] => (!c ? [] : c.op === 'compare' ? [c] : (c.conditions ?? []));

function build(join: 'and' | 'or', rows: Condition[]): Condition | undefined {
  if (rows.length === 0) return undefined;
  if (rows.length === 1) return rows[0];
  return { op: join, conditions: rows };
}

const useStyles = makeStyles({
  root: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXS },
  row: {
    display: 'grid',
    gridTemplateColumns: 'minmax(0, 1.2fr) minmax(0, 1fr) minmax(0, 1fr) auto',
    gap: tokens.spacingHorizontalXS,
    alignItems: 'center',
    '& .fui-Input, & .fui-Select': { minWidth: 0, width: '100%' },
  },
  advanced: { fontFamily: tokens.fontFamilyMonospace, fontSize: tokens.fontSizeBase200, background: tokens.colorNeutralBackground3, padding: tokens.spacingVerticalXS, borderRadius: tokens.borderRadiusMedium },
});

export function ConditionEditor({
  label,
  value,
  fields,
  onChange,
}: {
  label: string;
  value: Condition | undefined;
  /** Fields that can be referenced (other fields on the same form). */
  fields: Field[];
  onChange: (c: Condition | undefined) => void;
}) {
  const s = useStyles();
  const listId = useId();
  if (!isSimple(value)) {
    return (
      <div className={s.root}>
        <Text size={200} weight="semibold">
          {label}
        </Text>
        <div className={s.advanced}>{describeCondition(value)}</div>
        <Text size={100}>Edited in the rule builder. Clear it to use the simple editor here.</Text>
        <Button size="small" icon={<DismissRegular />} onClick={() => onChange(undefined)}>
          Clear
        </Button>
      </div>
    );
  }
  const join: 'and' | 'or' = value?.op === 'or' ? 'or' : 'and';
  const rows = leaves(value);
  const setRow = (i: number, patch: Partial<Condition>) => onChange(build(join, rows.map((r, j) => (j === i ? { ...r, ...patch } : r))));
  const firstField = fields[0];

  return (
    <div className={s.root} role="group" aria-label={label}>
      <Text size={200} weight="semibold">
        {label}
      </Text>
      {rows.length === 0 && <Text size={200}>Always</Text>}
      {rows.length > 1 && (
        <Select size="small" aria-label={`${label} join`} value={join} onChange={(_, d) => onChange(build(d.value as 'and' | 'or', rows))}>
          <option value="and">All of these are true</option>
          <option value="or">Any of these is true</option>
        </Select>
      )}
      <datalist id={listId}>
        {fields.map((f) => (
          <option key={f.id} value={`form.${f.id}`}>
            {f.label.en}
          </option>
        ))}
      </datalist>
      {rows.map((r, i) => (
        <div className={s.row} key={i}>
          <Input size="small" aria-label={`${label} ${i + 1} field`} list={listId} value={r.left ?? ''} onChange={(_, d) => setRow(i, { left: d.value })} />
          <Select size="small" aria-label={`${label} ${i + 1} operator`} value={r.operator ?? 'eq'} onChange={(_, d) => setRow(i, { operator: d.value as ConditionOperator, right: r.right })}>
            {OPERATORS.map((o) => (
              <option key={o.value} value={o.value}>
                {o.label}
              </option>
            ))}
          </Select>
          {NO_RIGHT.includes(r.operator ?? 'eq') ? (
            <span />
          ) : (
            <Input
              size="small"
              aria-label={`${label} ${i + 1} value`}
              value={formatLiteral(r.right)}
              onChange={(_, d) => setRow(i, { right: parseLiteral(d.value, r.operator) })}
            />
          )}
          <Button size="small" appearance="subtle" icon={<DismissRegular />} aria-label={`Remove ${label} ${i + 1}`} onClick={() => onChange(build(join, rows.filter((_, j) => j !== i)))} />
        </div>
      ))}
      <Button
        size="small"
        appearance="subtle"
        icon={<AddRegular />}
        onClick={() => onChange(build(join, [...rows, { op: 'compare', left: firstField ? `form.${firstField.id}` : 'form.', operator: 'eq', right: true }]))}
      >
        Add condition
      </Button>
    </div>
  );
}
