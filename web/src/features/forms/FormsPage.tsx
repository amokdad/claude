import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { SummaryTable } from '@/shared/SummaryTable';
import { t } from '@/shared/i18n';

/** Forms designer (dnd-kit, bound/owned fields, validation, conditional visibility, en/ar). Owned by the Forms workstream. */
export function FormsPage() {
  const { definition, lang } = useDefinition();
  const forms = definition.forms ?? [];
  return (
    <>
      <PageHeader title={lang === 'ar' ? 'النماذج' : 'Forms'} subtitle={`${forms.length} forms`} stub />
      <SummaryTable
        columns={['Form', 'Channel', 'Table', 'Sections', 'Fields']}
        rows={forms.map((f) => [t(f.name, lang), f.channel, f.table, f.sections.length, f.sections.reduce((n, s) => n + s.fields.length, 0)])}
      />
    </>
  );
}
