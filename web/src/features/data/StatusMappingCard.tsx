import { useState } from 'react';
import {
  Badge,
  Button,
  Card,
  Dropdown,
  Input,
  makeStyles,
  Option,
  OptionGroup,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  Text,
  tokens,
} from '@fluentui/react-components';
import { useDefinition } from '@/state/DefinitionContext';
import { t } from '@/shared/i18n';
import type { Catalog } from './dataverseApi';
import { catalogLabel } from './dataverseApi';
import { mappingFor, newStatusOptions, setStatusMapping, statusTargets } from './catalogModel';

const useStyles = makeStyles({
  card: { flexShrink: 0 },
  muted: { color: tokens.colorNeutralForeground3 },
  row: { display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: tokens.spacingHorizontalXS },
});

const NONE = 'none';
const NEW = 'owned:__new__';

/** Maps journey statuses onto the case table (generated) and onto existing status fields of bound tables. */
export function StatusMappingCard({ catalog }: { catalog?: Catalog }) {
  const s = useStyles();
  const { definition, update, lang } = useDefinition();
  const ar = lang === 'ar';
  const statuses = definition.journey.statusModel ?? [];
  const caseTable = definition.data?.tables?.find((x) => x.isCaseTable);
  const targets = statusTargets(definition, catalog);
  const [adding, setAdding] = useState<{ statusId: string; table: string; en: string; ar: string } | undefined>();

  if (statuses.length === 0) return null;

  return (
    <Card className={s.card} aria-label={ar ? 'ربط الحالات' : 'Status mapping'}>
      <Text as="h3" weight="semibold">
        {ar ? 'ربط الحالات' : 'Status mapping'}
      </Text>
      <Text size={200} className={s.muted}>
        {ar
          ? 'تُربط حالات الرحلة بحالة الطلب المملوكة وبحالة الجداول الموجودة. تُضاف القيم الجديدة ويُعاد استخدام الموجودة.'
          : 'Journey states map onto the owned request status and existing status fields. New values are added, existing ones reused.'}
      </Text>
      <Table size="small">
        <TableHeader>
          <TableRow>
            <TableHeaderCell>{ar ? 'حالة الرحلة' : 'Journey state'}</TableHeaderCell>
            {caseTable && (
              <TableHeaderCell>
                {t(caseTable.displayName, lang)} · statuscode ({ar ? 'مملوك' : 'owned'})
              </TableHeaderCell>
            )}
            {targets.map((tg) => (
              <TableHeaderCell key={tg.table}>
                {tg.table} · {tg.column} ({ar ? 'موجود' : 'existing'})
              </TableHeaderCell>
            ))}
          </TableRow>
        </TableHeader>
        <TableBody>
          {statuses.map((st) => (
            <TableRow key={st.id}>
              <TableCell>
                <Text weight="semibold">{t(st.label, lang)}</Text>
              </TableCell>
              {caseTable && (
                <TableCell>
                  {t(st.label, lang)}{' '}
                  <Badge appearance="tint" color="brand" size="small">
                    {ar ? 'جديد' : 'new'}
                  </Badge>
                </TableCell>
              )}
              {targets.map((tg) => {
                const m = mappingFor(definition, st.id, tg.table, tg.column);
                const added = newStatusOptions(definition, tg.table, tg.column);
                const value = !m ? NONE : m.mode === 'bound' ? `bound:${m.value}` : `owned:${m.label?.en ?? ''}`;
                const text = !m
                  ? ar ? 'غير مربوط' : 'Not mapped'
                  : m.mode === 'bound'
                    ? catalogLabel(tg.live?.options?.find((o) => o.value === m.value)?.label, lang) || String(m.value)
                    : `${t(m.label, lang)} (+)`;
                const isAdding = adding?.statusId === st.id && adding.table === tg.table;
                return (
                  <TableCell key={tg.table}>
                    {isAdding ? (
                      <div className={s.row}>
                        <Input size="small" aria-label="English label" placeholder="English" value={adding.en} onChange={(_, d) => setAdding({ ...adding, en: d.value })} />
                        <Input size="small" aria-label="Arabic label" placeholder="العربية" dir="rtl" value={adding.ar} onChange={(_, d) => setAdding({ ...adding, ar: d.value })} />
                        <Button
                          size="small"
                          appearance="primary"
                          disabled={!adding.en.trim()}
                          onClick={() => {
                            const label = adding.ar.trim() ? { en: adding.en.trim(), ar: adding.ar.trim() } : { en: adding.en.trim() };
                            update((d) => setStatusMapping(d, st.id, tg.table, { mode: 'owned', label }, tg.column));
                            setAdding(undefined);
                          }}
                        >
                          {ar ? 'إضافة' : 'Add'}
                        </Button>
                        <Button size="small" appearance="subtle" onClick={() => setAdding(undefined)}>
                          {ar ? 'إلغاء' : 'Cancel'}
                        </Button>
                      </div>
                    ) : (
                      <Dropdown
                        size="small"
                        aria-label={`${t(st.label, lang)} → ${tg.table}`}
                        value={text}
                        selectedOptions={[value]}
                        onOptionSelect={(_, d) => {
                          const v = d.optionValue ?? NONE;
                          if (v === NEW) return setAdding({ statusId: st.id, table: tg.table, en: '', ar: '' });
                          update((def) => {
                            if (v === NONE) return setStatusMapping(def, st.id, tg.table, null, tg.column);
                            if (v.startsWith('bound:')) return setStatusMapping(def, st.id, tg.table, { mode: 'bound', value: Number(v.slice(6)) }, tg.column);
                            const label = added.find((l) => `owned:${l.en}` === v) ?? { en: v.slice(6) };
                            return setStatusMapping(def, st.id, tg.table, { mode: 'owned', label }, tg.column);
                          });
                        }}
                      >
                        <Option value={NONE}>{ar ? 'غير مربوط' : 'Not mapped'}</Option>
                        {(tg.live?.options?.length ?? 0) > 0 && (
                          <OptionGroup label={ar ? 'موجود' : 'Existing'}>
                            {tg.live!.options!.map((o) => (
                              <Option key={o.value} value={`bound:${o.value}`} text={catalogLabel(o.label, lang)}>
                                {`${catalogLabel(o.label, lang)} (${o.value})`}
                              </Option>
                            ))}
                          </OptionGroup>
                        )}
                        <OptionGroup label={ar ? 'يُضاف' : 'Added by this service'}>
                          {added.map((l) => (
                            <Option key={l.en} value={`owned:${l.en}`} text={t(l, lang)}>
                              {`+ ${t(l, lang)}`}
                            </Option>
                          ))}
                          <Option value={NEW} text={ar ? 'خيار جديد…' : 'New option…'}>
                            {ar ? 'خيار جديد…' : 'New option…'}
                          </Option>
                        </OptionGroup>
                      </Dropdown>
                    )}
                  </TableCell>
                );
              })}
            </TableRow>
          ))}
        </TableBody>
      </Table>
      {targets.length === 0 && (
        <Text size={200} className={s.muted}>
          {ar ? 'لا توجد جداول مرتبطة بحقل حالة.' : 'No bound table with a status field. Use an existing table to map statuses onto it.'}
        </Text>
      )}
    </Card>
  );
}
