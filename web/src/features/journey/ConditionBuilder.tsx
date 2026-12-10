import { Button, Checkbox, Input, makeStyles, Select, Text, tokens } from '@fluentui/react-components';
import { AddRegular, DeleteRegular } from '@fluentui/react-icons';
import type { Condition, ConditionOperator } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import {
  isMulti,
  isUnary,
  newCompare,
  newGroup,
  OPERATOR_LABEL,
  operatorsFor,
  parseLiteral,
  type FieldRef,
} from './conditions';
import { L } from './labels';

const useStyles = makeStyles({
  group: {
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalXS,
    padding: tokens.spacingHorizontalS,
    borderInlineStartWidth: '3px',
    borderInlineStartStyle: 'solid',
    borderInlineStartColor: tokens.colorBrandStroke2,
    background: tokens.colorNeutralBackground2,
    borderRadius: tokens.borderRadiusMedium,
  },
  or: { borderInlineStartColor: tokens.colorPaletteMarigoldBorder2 },
  not: { borderInlineStartColor: tokens.colorPaletteRedBorder2 },
  row: { display: 'flex', flexWrap: 'wrap', gap: tokens.spacingHorizontalXS, alignItems: 'center' },
  grow: { flex: '1 1 120px', minWidth: '0' },
  options: { display: 'flex', flexWrap: 'wrap', gap: tokens.spacingHorizontalXS },
});

const GROUP_LABEL: Record<string, string> = { form: 'Form', var: 'Variables', case: 'Case', step: 'Steps', user: 'User' };

interface Props {
  value: Condition | undefined;
  onChange: (c: Condition | undefined) => void;
  catalog: FieldRef[];
  lang: Lang;
  /** Root only: offer "remove condition". */
  removable?: boolean;
}

/**
 * Visual AND/OR/NOT rule builder over any field the definition knows: form fields (choices
 * render as option pickers, lookups can compare to a record id or another field), variables,
 * case status, step outcomes and user roles. Stores the schema's recursive Condition shape.
 */
export function ConditionBuilder({ value, onChange, catalog, lang, removable }: Props) {
  if (!value) {
    return (
      <div>
        <Button size="small" icon={<AddRegular />} onClick={() => onChange(newGroup('and'))}>
          {L('Add condition', 'إضافة شرط', lang)}
        </Button>
      </div>
    );
  }
  return <Node value={value} onChange={(c) => onChange(c)} onRemove={removable ? () => onChange(undefined) : undefined} catalog={catalog} lang={lang} depth={0} />;
}

function Node({
  value,
  onChange,
  onRemove,
  catalog,
  lang,
  depth,
}: {
  value: Condition;
  onChange: (c: Condition) => void;
  onRemove?: () => void;
  catalog: FieldRef[];
  lang: Lang;
  depth: number;
}) {
  const s = useStyles();
  if (value.op === 'and' || value.op === 'or' || value.op === 'not')
    return <Group value={value} onChange={onChange} onRemove={onRemove} catalog={catalog} lang={lang} depth={depth} />;
  if (value.op === 'expr') return <ExprRow value={value} onChange={onChange} onRemove={onRemove} lang={lang} />;
  if (value.op === 'always')
    return (
      <div className={s.row}>
        <Text>{L('Always', 'دائماً', lang)}</Text>
        {onRemove && <Button size="small" appearance="subtle" icon={<DeleteRegular />} aria-label={L('Remove', 'حذف', lang)} onClick={onRemove} />}
      </div>
    );
  return <CompareRow value={value} onChange={onChange} onRemove={onRemove} catalog={catalog} lang={lang} />;
}

function Group({
  value,
  onChange,
  onRemove,
  catalog,
  lang,
  depth,
}: {
  value: Condition;
  onChange: (c: Condition) => void;
  onRemove?: () => void;
  catalog: FieldRef[];
  lang: Lang;
  depth: number;
}) {
  const s = useStyles();
  const kids = value.conditions ?? [];
  const setKids = (conditions: Condition[]) => onChange({ ...value, conditions });
  return (
    <div className={`${s.group} ${value.op === 'or' ? s.or : value.op === 'not' ? s.not : ''}`} data-testid="condition-group">
      <div className={s.row}>
        <Select
          size="small"
          aria-label={L('Group operator', 'نوع المجموعة', lang)}
          value={value.op}
          onChange={(_, d) => onChange({ ...value, op: d.value as Condition['op'] })}
        >
          <option value="and">{L('ALL of (AND)', 'كل الشروط (و)', lang)}</option>
          <option value="or">{L('ANY of (OR)', 'أي شرط (أو)', lang)}</option>
          <option value="not">{L('NONE of (NOT)', 'لا شيء (ليس)', lang)}</option>
        </Select>
        <span className={s.grow} />
        {onRemove && (
          <Button size="small" appearance="subtle" icon={<DeleteRegular />} aria-label={L('Remove group', 'حذف المجموعة', lang)} onClick={onRemove} />
        )}
      </div>
      {kids.map((k, i) => (
        <Node
          key={i}
          value={k}
          depth={depth + 1}
          catalog={catalog}
          lang={lang}
          onChange={(c) => setKids(kids.map((x, j) => (j === i ? c : x)))}
          onRemove={() => setKids(kids.filter((_, j) => j !== i))}
        />
      ))}
      <div className={s.row}>
        <Button size="small" icon={<AddRegular />} onClick={() => setKids([...kids, newCompare(catalog[0]?.path ?? '')])}>
          {L('Rule', 'قاعدة', lang)}
        </Button>
        {depth < 3 && (
          <Button size="small" icon={<AddRegular />} onClick={() => setKids([...kids, newGroup(value.op === 'and' ? 'or' : 'and')])}>
            {L('Group', 'مجموعة', lang)}
          </Button>
        )}
        <Button size="small" appearance="subtle" onClick={() => setKids([...kids, { op: 'expr', expression: '' }])}>
          {L('Expression', 'تعبير', lang)}
        </Button>
      </div>
    </div>
  );
}

function ExprRow({ value, onChange, onRemove, lang }: { value: Condition; onChange: (c: Condition) => void; onRemove?: () => void; lang: Lang }) {
  const s = useStyles();
  return (
    <div className={s.row}>
      <Input
        className={s.grow}
        size="small"
        aria-label={L('Expression', 'تعبير', lang)}
        placeholder="form.x > 3 && var.y == true"
        value={value.expression ?? ''}
        onChange={(_, d) => onChange({ ...value, expression: d.value })}
      />
      {onRemove && <Button size="small" appearance="subtle" icon={<DeleteRegular />} aria-label={L('Remove', 'حذف', lang)} onClick={onRemove} />}
    </div>
  );
}

function CompareRow({
  value,
  onChange,
  onRemove,
  catalog,
  lang,
}: {
  value: Condition;
  onChange: (c: Condition) => void;
  onRemove?: () => void;
  catalog: FieldRef[];
  lang: Lang;
}) {
  const s = useStyles();
  const field = catalog.find((f) => f.path === value.left);
  const ops = operatorsFor(field?.kind);
  const groups = [...new Set(catalog.map((f) => f.group))];
  const useRef = value.rightRef !== undefined;

  const setField = (path: string) => {
    const f = catalog.find((x) => x.path === path);
    const nextOps = operatorsFor(f?.kind);
    const operator = value.operator && nextOps.includes(value.operator) ? value.operator : nextOps[0];
    onChange({ op: 'compare', left: path, operator, right: f?.kind === 'boolean' ? true : '' });
  };
  const setOperator = (op: ConditionOperator) => {
    const next: Condition = { ...value, operator: op };
    if (isUnary(op)) {
      delete next.right;
      delete next.rightRef;
    } else if (isMulti(op) || op === 'between') {
      if (!Array.isArray(next.right)) next.right = next.right === '' || next.right === undefined ? [] : [next.right];
    } else if (Array.isArray(next.right)) next.right = next.right[0] ?? '';
    onChange(next);
  };

  return (
    <div className={s.row} data-testid="condition-rule">
      <Select
        className={s.grow}
        size="small"
        aria-label={L('Field', 'الحقل', lang)}
        value={value.left ?? ''}
        onChange={(_, d) => setField(d.value)}
      >
        {!field && <option value={value.left ?? ''}>{value.left || L('Pick a field…', 'اختر حقلاً…', lang)}</option>}
        {groups.map((g) => (
          <optgroup key={g} label={GROUP_LABEL[g]}>
            {catalog
              .filter((f) => f.group === g)
              .map((f) => (
                <option key={f.path} value={f.path}>
                  {t(f.label, lang)}
                  {f.kind === 'lookup' ? ' ⌕' : ''}
                </option>
              ))}
          </optgroup>
        ))}
      </Select>
      <Select size="small" aria-label={L('Operator', 'المعامل', lang)} value={value.operator ?? 'eq'} onChange={(_, d) => setOperator(d.value as ConditionOperator)}>
        {ops.map((o) => (
          <option key={o} value={o}>
            {t(OPERATOR_LABEL[o], lang)}
          </option>
        ))}
      </Select>
      {!isUnary(value.operator) && (
        <>
          {useRef ? (
            <Select
              className={s.grow}
              size="small"
              aria-label={L('Compare with field', 'قارن بحقل', lang)}
              value={value.rightRef ?? ''}
              onChange={(_, d) => onChange({ ...value, rightRef: d.value })}
            >
              <option value="">{L('Pick a field…', 'اختر حقلاً…', lang)}</option>
              {catalog
                .filter((f) => f.path !== value.left)
                .map((f) => (
                  <option key={f.path} value={f.path}>
                    {t(f.label, lang)}
                  </option>
                ))}
            </Select>
          ) : (
            <ValueEditor value={value} onChange={onChange} field={field} lang={lang} />
          )}
          <Button
            size="small"
            appearance="subtle"
            title={L('Compare with another field', 'قارن بحقل آخر', lang)}
            aria-pressed={useRef}
            onClick={() => {
              const next = { ...value };
              if (useRef) {
                delete next.rightRef;
                next.right = '';
              } else {
                delete next.right;
                next.rightRef = '';
              }
              onChange(next);
            }}
          >
            {useRef ? L('value', 'قيمة', lang) : L('field', 'حقل', lang)}
          </Button>
        </>
      )}
      {onRemove && <Button size="small" appearance="subtle" icon={<DeleteRegular />} aria-label={L('Remove rule', 'حذف القاعدة', lang)} onClick={onRemove} />}
    </div>
  );
}

function ValueEditor({ value, onChange, field, lang }: { value: Condition; onChange: (c: Condition) => void; field?: FieldRef; lang: Lang }) {
  const s = useStyles();
  const kind = field?.kind;
  const set = (right: unknown) => onChange({ ...value, right });
  const label = L('Value', 'القيمة', lang);

  if (value.operator === 'between') {
    const arr = Array.isArray(value.right) ? value.right : [];
    const type = kind === 'date' ? 'date' : 'number';
    return (
      <>
        <Input size="small" type={type} aria-label={L('From', 'من', lang)} value={String(arr[0] ?? '')} onChange={(_, d) => set([parseLiteral(d.value, kind), arr[1] ?? ''])} />
        <Input size="small" type={type} aria-label={L('To', 'إلى', lang)} value={String(arr[1] ?? '')} onChange={(_, d) => set([arr[0] ?? '', parseLiteral(d.value, kind)])} />
      </>
    );
  }

  if (field?.options?.length) {
    if (isMulti(value.operator) || (kind === 'multiChoice' && value.operator === 'contains' && Array.isArray(value.right))) {
      const arr = Array.isArray(value.right) ? value.right.map(String) : [];
      return (
        <div className={s.options} role="group" aria-label={label}>
          {field.options.map((o) => (
            <Checkbox
              key={String(o.value)}
              label={t(o.label, lang)}
              checked={arr.includes(String(o.value))}
              onChange={(_, d) =>
                set(
                  d.checked
                    ? [...(Array.isArray(value.right) ? value.right : []), o.value]
                    : (Array.isArray(value.right) ? value.right : []).filter((x) => String(x) !== String(o.value)),
                )
              }
            />
          ))}
        </div>
      );
    }
    return (
      <Select
        className={s.grow}
        size="small"
        aria-label={label}
        value={String(value.right ?? '')}
        onChange={(_, d) => set(field.options!.find((o) => String(o.value) === d.value)?.value ?? d.value)}
      >
        <option value="">—</option>
        {field.options.map((o) => (
          <option key={String(o.value)} value={String(o.value)}>
            {t(o.label, lang)}
          </option>
        ))}
      </Select>
    );
  }

  if (kind === 'boolean') {
    return (
      <Select size="small" aria-label={label} value={String(value.right ?? 'true')} onChange={(_, d) => set(d.value === 'true')}>
        <option value="true">{L('Yes', 'نعم', lang)}</option>
        <option value="false">{L('No', 'لا', lang)}</option>
      </Select>
    );
  }

  if (isMulti(value.operator)) {
    const arr = Array.isArray(value.right) ? value.right : [];
    return (
      <Input
        className={s.grow}
        size="small"
        aria-label={label}
        placeholder={L('comma, separated', 'قيم، مفصولة', lang)}
        value={arr.join(', ')}
        onChange={(_, d) =>
          set(
            d.value
              .split(',')
              .map((x) => x.trim())
              .filter(Boolean)
              .map((x) => parseLiteral(x, kind)),
          )
        }
      />
    );
  }

  return (
    <Input
      className={s.grow}
      size="small"
      type={kind === 'number' ? 'number' : kind === 'date' ? 'date' : 'text'}
      aria-label={label}
      placeholder={kind === 'lookup' ? L(`${field?.lookupTable ?? 'record'} id`, 'معرّف السجل', lang) : undefined}
      value={String(value.right ?? '')}
      onChange={(_, d) => set(parseLiteral(d.value, kind))}
    />
  );
}
