import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { SummaryTable } from '@/shared/SummaryTable';
import { t } from '@/shared/i18n';

/** Data catalog: tables, columns, choices, bound vs owned. Owned by the Data / Dataverse workstream. */
export function DataPage() {
  const { definition, lang } = useDefinition();
  const tables = definition.data?.tables ?? [];
  return (
    <>
      <PageHeader title={lang === 'ar' ? 'البيانات' : 'Data'} subtitle={`${tables.length} tables · prefix ${definition.data?.publisherPrefix ?? '—'}`} stub />
      <SummaryTable columns={['Table', 'Display name', 'Mode', 'Columns']} rows={tables.map((tb) => [tb.logicalName, t(tb.displayName, lang), tb.mode, tb.columns?.length ?? 0])} />
    </>
  );
}
