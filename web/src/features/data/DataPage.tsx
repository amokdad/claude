import { useMemo, useState } from 'react';
import {
  Badge,
  Button,
  Card,
  Dropdown,
  Field,
  Input,
  makeStyles,
  mergeClasses,
  Option,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  Text,
  ToggleButton,
  tokens,
} from '@fluentui/react-components';
import { AddRegular, DeleteRegular, LinkRegular, ShieldCheckmarkRegular } from '@fluentui/react-icons';
import type { ColumnType } from '@/generated/serviceDefinition';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { t, type Lang } from '@/shared/i18n';
import { EnvironmentBar } from './EnvironmentBar';
import { StatusMappingCard } from './StatusMappingCard';
import { ChoiceSetsCard } from './ChoiceSetsCard';
import { DriftCard } from './DriftCard';
import { dataverseStore, useDataverse } from './useDataverse';
import {
  addOwnedColumn,
  addOwnedTable,
  bindColumn,
  bindTable,
  columnRows,
  ownedName,
  removeColumn,
  removeTable,
  tableRows,
  validateNewName,
  type CatalogState,
} from './catalogModel';

export const stateBadge: Record<CatalogState, { color: 'informative' | 'brand' | 'subtle' | 'warning'; en: string; ar: string }> = {
  bound: { color: 'informative', en: 'Bound', ar: 'مرتبط' },
  owned: { color: 'brand', en: 'Owned', ar: 'مملوك' },
  readOnly: { color: 'subtle', en: 'Read only', ar: 'للقراءة فقط' },
  drift: { color: 'warning', en: 'Bound · drift', ar: 'مرتبط · انحراف' },
};

export function StateBadge({ state, lang }: { state: CatalogState; lang: Lang }) {
  const b = stateBadge[state];
  return (
    <Badge appearance="tint" color={b.color}>
      {lang === 'ar' ? b.ar : b.en}
    </Badge>
  );
}

const COLUMN_TYPES: ColumnType[] = ['string', 'memo', 'integer', 'decimal', 'money', 'boolean', 'date', 'datetime', 'choice', 'multiChoice', 'lookup', 'file', 'image', 'autoNumber'];
type Filter = 'all' | 'bound' | 'owned' | 'readOnly';
const FILTERS: { id: Filter; en: string; ar: string }[] = [
  { id: 'all', en: 'All', ar: 'الكل' },
  { id: 'bound', en: 'Bound', ar: 'مرتبط' },
  { id: 'owned', en: 'Owned', ar: 'مملوك' },
  { id: 'readOnly', en: 'Read only', ar: 'للقراءة فقط' },
];

const useStyles = makeStyles({
  card: { flexShrink: 0 },
  rules: { display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))', gap: tokens.spacingHorizontalM },
  rule: { borderInlineStartWidth: '3px', borderInlineStartStyle: 'solid', borderInlineStartColor: tokens.colorNeutralStroke1, paddingInlineStart: tokens.spacingHorizontalM, display: 'flex', flexDirection: 'column' },
  ruleOwn: { borderInlineStartColor: tokens.colorBrandStroke1 },
  ruleAdd: { borderInlineStartColor: tokens.colorPaletteGreenBorder2 },
  layout: { flexShrink: 0, display: 'grid', gridTemplateColumns: 'minmax(240px, 320px) 1fr', gap: tokens.spacingHorizontalM, alignItems: 'start' },
  stack: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalM, minWidth: 0 },
  row: { display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: tokens.spacingHorizontalS },
  list: { listStyle: 'none', margin: 0, padding: 0, display: 'flex', flexDirection: 'column', gap: '2px', maxHeight: '60vh', overflowY: 'auto' },
  item: {
    width: '100%',
    display: 'grid',
    gridTemplateColumns: '1fr auto',
    gap: '2px',
    textAlign: 'start',
    padding: `${tokens.spacingVerticalS} ${tokens.spacingHorizontalS}`,
    border: 'none',
    borderRadius: tokens.borderRadiusMedium,
    background: 'transparent',
    cursor: 'pointer',
    color: tokens.colorNeutralForeground1,
    ':hover': { background: tokens.colorNeutralBackground1Hover },
  },
  on: { background: tokens.colorBrandBackground2 },
  mono: { fontFamily: tokens.fontFamilyMonospace, fontSize: tokens.fontSizeBase200, color: tokens.colorNeutralForeground3 },
  muted: { color: tokens.colorNeutralForeground3 },
  warn: { color: tokens.colorPaletteDarkOrangeForeground1 },
});

/** Data catalog: environment metadata merged with the design. Owned by the Org & Data workstream. */
export function DataPage() {
  const s = useStyles();
  const { definition, update, lang } = useDefinition();
  const dv = useDataverse();
  const ar = lang === 'ar';
  const [filter, setFilter] = useState<Filter>('all');
  const [search, setSearch] = useState('');
  const [selected, setSelected] = useState<string | undefined>(definition.data?.tables?.[0]?.logicalName);
  const [newTable, setNewTable] = useState('');
  const [newColumn, setNewColumn] = useState<{ name: string; type: ColumnType }>({ name: '', type: 'string' });

  const drift = useMemo(() => dv.drift?.items ?? [], [dv.drift]);
  const rows = useMemo(() => tableRows(definition, dv.catalog, drift), [definition, dv.catalog, drift]);
  const visible = rows.filter(
    (r) =>
      (filter === 'all' || r.state === filter || (filter === 'bound' && r.state === 'drift')) &&
      (!search || `${r.logicalName} ${r.displayName.en} ${r.displayName.ar ?? ''}`.toLowerCase().includes(search.toLowerCase())),
  );
  const row = rows.find((r) => r.logicalName === selected) ?? rows[0];
  const columns = row ? columnRows(row, drift) : [];
  const prefix = definition.data?.publisherPrefix;
  const tableName = ownedName(prefix, newTable);
  const tableError = newTable ? validateNewName(definition, dv.catalog, tableName) : undefined;
  const columnName = ownedName(prefix, newColumn.name);
  const columnError = row && newColumn.name ? validateNewName(definition, dv.catalog, columnName, row.logicalName) : undefined;
  const inDesign = rows.filter((r) => r.design).length;

  return (
    <>
      <PageHeader
        title={ar ? 'كتالوج البيانات' : 'Data catalog'}
        subtitle={`${inDesign} ${ar ? 'جدول في التصميم' : 'tables in the design'} · ${ar ? 'البادئة' : 'prefix'} ${prefix ?? '—'}`}
      />
      <EnvironmentBar dv={dv} lang={lang} />

      <Card className={s.card}>
        <div className={s.rules}>
          <div className={s.rule}>
            <Text weight="semibold">{ar ? 'اقرأ كل شيء' : 'Read everything'}</Text>
            <Text size={200} className={s.muted}>
              {ar ? 'يقرأ المصمم كل جدول وعمود حتى تتمكن الخطوات من الارتباط بالموجود.' : 'The designer reads every table and column, so steps can bind to what already exists.'}
            </Text>
          </div>
          <div className={mergeClasses(s.rule, s.ruleOwn)}>
            <Text weight="semibold">{ar ? 'امتلك فقط ما تنشئه' : 'Own only what you create'}</Text>
            <Text size={200} className={s.muted}>
              {ar ? 'الجداول والأعمدة الجديدة مملوكة لهذه الخدمة وتُنشأ عند النشر.' : 'New tables and columns are owned by this service and generated on deploy.'}
            </Text>
          </div>
          <div className={mergeClasses(s.rule, s.ruleAdd)}>
            <Text weight="semibold">{ar ? 'وسّع بالإضافة فقط' : 'Extend additively'}</Text>
            <Text size={200} className={s.muted}>
              {ar ? 'لا يتم تعديل المخطط الموجود أو حذفه. نضيف فقط خيارات ونماذج وشبكات فرعية.' : 'Existing schema is never altered or deleted. We only add options, forms and subgrids.'}
            </Text>
          </div>
        </div>
      </Card>

      <div className={s.layout}>
        <Card>
          <div className={s.row} role="group" aria-label={ar ? 'تصفية' : 'Filter'}>
            {FILTERS.map((f) => (
              <ToggleButton key={f.id} size="small" shape="circular" checked={filter === f.id} onClick={() => setFilter(f.id)}>
                {ar ? f.ar : f.en}
              </ToggleButton>
            ))}
          </div>
          <Input size="small" placeholder={ar ? 'بحث' : 'Search tables'} value={search} onChange={(_, d) => setSearch(d.value)} aria-label={ar ? 'بحث' : 'Search tables'} />
          <ul className={s.list} aria-label={ar ? 'الجداول' : 'Tables'}>
            {visible.map((r) => (
              <li key={r.logicalName}>
                <button type="button" className={mergeClasses(s.item, r.logicalName === row?.logicalName && s.on)} onClick={() => setSelected(r.logicalName)} aria-current={r.logicalName === row?.logicalName}>
                  <Text weight="semibold">{t(r.displayName, lang)}</Text>
                  <StateBadge state={r.state} lang={lang} />
                  <span className={s.mono}>{r.logicalName}</span>
                  {r.design && !r.exists && dv.catalog && (
                    <Text size={100} className={r.design.mode === 'bound' ? s.warn : s.muted}>
                      {r.design.mode === 'bound' ? (ar ? 'غير موجود' : 'not found') : ar ? 'جديد' : 'new'}
                    </Text>
                  )}
                </button>
              </li>
            ))}
          </ul>
          <Field label={ar ? 'جدول جديد مملوك' : 'New owned table'} validationMessage={tableError} validationState={tableError ? 'error' : 'none'} hint={newTable && !tableError ? tableName : undefined}>
            <div className={s.row}>
              <Input size="small" value={newTable} onChange={(_, d) => setNewTable(d.value)} placeholder={ar ? 'الاسم' : 'Name'} />
              <Button
                size="small"
                icon={<AddRegular />}
                disabled={!newTable || !!tableError}
                onClick={() => {
                  update((d) => addOwnedTable(d, tableName, { en: newTable }));
                  setSelected(tableName);
                  setNewTable('');
                }}
              >
                {ar ? 'إضافة' : 'Add'}
              </Button>
            </div>
          </Field>
        </Card>

        <div className={s.stack}>
          {row && (
            <Card className={s.card} aria-label={ar ? 'تفاصيل الجدول' : 'Table details'}>
              <div className={s.row}>
                <Text as="h2" size={500} weight="semibold">
                  {t(row.displayName, lang)}
                </Text>
                <span className={s.mono}>{row.logicalName}</span>
                <StateBadge state={row.state} lang={lang} />
                <span style={{ flex: 1 }} />
                {row.state === 'readOnly' && row.live && (
                  <Button size="small" appearance="primary" icon={<LinkRegular />} onClick={() => update((d) => bindTable(d, row.live!))}>
                    {ar ? 'استخدام هذا الجدول' : 'Use this table'}
                  </Button>
                )}
                {row.design && (
                  <Button size="small" icon={<DeleteRegular />} onClick={() => update((d) => removeTable(d, row.logicalName))}>
                    {ar ? 'إزالة من التصميم' : 'Remove from design'}
                  </Button>
                )}
              </div>
              {row.live && row.live.forms.length > 0 && (
                <Text size={200} className={s.muted}>
                  {ar ? 'النماذج: ' : 'Forms: '}
                  {row.live.forms.map((f) => `${f.name} (${f.type})`).join(', ')}
                </Text>
              )}
              {row.live && !row.live.hasDetail && (
                <Text size={200} className={s.muted}>
                  {ar ? 'لم تُقرأ أعمدة هذا الجدول بعد.' : 'Columns of this standard table were not imported. Use it to import them on the next sync.'}
                </Text>
              )}
              <Table size="small" aria-label={ar ? 'الأعمدة' : 'Columns'}>
                <TableHeader>
                  <TableRow>
                    <TableHeaderCell>{ar ? 'العمود' : 'Column'}</TableHeaderCell>
                    <TableHeaderCell>{ar ? 'الاسم المعروض' : 'Display name'}</TableHeaderCell>
                    <TableHeaderCell>{ar ? 'النوع' : 'Type'}</TableHeaderCell>
                    <TableHeaderCell>{ar ? 'الحالة' : 'Status'}</TableHeaderCell>
                    <TableHeaderCell />
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {columns.map((c) => (
                    <TableRow key={c.logicalName}>
                      <TableCell>
                        <code>{c.logicalName}</code>
                      </TableCell>
                      <TableCell>{t(c.displayName, lang)}</TableCell>
                      <TableCell>{c.type}</TableCell>
                      <TableCell>
                        <StateBadge state={c.state} lang={lang} />
                        {c.drift && (
                          <Text size={200} block className={s.warn} title={c.drift.message}>
                            {c.drift.expected && c.drift.actual
                              ? `${ar ? 'تغيّر في البيئة' : 'Changed in environment'}: ${c.drift.expected} → ${c.drift.actual}`
                              : c.drift.message}
                          </Text>
                        )}
                        {c.design && !c.exists && dv.catalog && row.exists && (
                          <Text size={200} block className={s.muted}>
                            {ar ? 'يُنشأ عند النشر' : 'created on deploy'}
                          </Text>
                        )}
                      </TableCell>
                      <TableCell>
                        {c.state === 'readOnly' && c.live?.type && row.live ? (
                          <Button size="small" appearance="subtle" icon={<LinkRegular />} onClick={() => update((d) => bindColumn(d, row.live!, c.live!))}>
                            {ar ? 'استخدام' : 'Use'}
                          </Button>
                        ) : c.design ? (
                          <Button size="small" appearance="subtle" icon={<DeleteRegular />} aria-label={`${ar ? 'إزالة' : 'Remove'} ${c.logicalName}`} onClick={() => update((d) => removeColumn(d, row.logicalName, c.logicalName))} />
                        ) : null}
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
              {row.design && (
                <Field label={ar ? 'عمود جديد مملوك' : 'New owned column'} validationMessage={columnError} validationState={columnError ? 'error' : 'none'} hint={newColumn.name && !columnError ? `${columnName}${row.design.mode === 'bound' ? (ar ? ' · إضافة إلى جدول موجود' : ' · additive change to an existing table') : ''}` : undefined}>
                  <div className={s.row}>
                    <Input size="small" value={newColumn.name} onChange={(_, d) => setNewColumn((c) => ({ ...c, name: d.value }))} placeholder={ar ? 'الاسم' : 'Name'} />
                    <Dropdown size="small" aria-label={ar ? 'النوع' : 'Type'} value={newColumn.type} selectedOptions={[newColumn.type]} onOptionSelect={(_, d) => setNewColumn((c) => ({ ...c, type: d.optionValue as ColumnType }))}>
                      {COLUMN_TYPES.map((ct) => (
                        <Option key={ct} value={ct}>
                          {ct}
                        </Option>
                      ))}
                    </Dropdown>
                    <Button
                      size="small"
                      icon={<AddRegular />}
                      disabled={!newColumn.name || !!columnError}
                      onClick={() => {
                        update((d) => addOwnedColumn(d, row.logicalName, { logicalName: columnName, type: newColumn.type, displayName: { en: newColumn.name } }));
                        setNewColumn({ name: '', type: 'string' });
                      }}
                    >
                      {ar ? 'إضافة عمود' : 'Add column'}
                    </Button>
                  </div>
                </Field>
              )}
            </Card>
          )}

          <StatusMappingCard catalog={dv.catalog} />

          <ChoiceSetsCard />

          <DriftCard
            report={dv.drift}
            busy={!!dv.busy.drift}
            disabled={!dv.environment || dv.offline}
            lang={lang}
            area="data"
            onCheck={() => void dataverseStore.checkDrift(definition)}
            icon={<ShieldCheckmarkRegular />}
          />
        </div>
      </div>
    </>
  );
}
