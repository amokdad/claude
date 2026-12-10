import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { SummaryTable } from '@/shared/SummaryTable';

/** Version history, diff, in-flight migration policy. Owned by the Versions & Deploy workstream. */
export function VersionsPage() {
  const { definition, lang } = useDefinition();
  const v = definition.versioning;
  return (
    <>
      <PageHeader title={lang === 'ar' ? 'الإصدارات' : 'Versions'} subtitle={`Current ${v.version} (${v.status}) · in-flight: ${v.inFlightPolicy ?? '—'}`} stub />
      <SummaryTable columns={['Version', 'Summary']} rows={(v.changeLog ?? []).map((c) => [c.version, c.summary])} />
    </>
  );
}
