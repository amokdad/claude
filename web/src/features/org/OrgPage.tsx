import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { SummaryTable } from '@/shared/SummaryTable';
import { t } from '@/shared/i18n';

/** Teams, users, roles, BUs and their Dataverse / web role mapping. Owned by the Org workstream. */
export function OrgPage() {
  const { definition, lang } = useDefinition();
  const org = definition.org ?? {};
  return (
    <>
      <PageHeader title={lang === 'ar' ? 'الهيكل التنظيمي' : 'Org'} subtitle={`${org.teams?.length ?? 0} teams · ${org.users?.length ?? 0} users · ${org.roles?.length ?? 0} roles`} stub />
      <SummaryTable columns={['Team', 'Type', 'Business unit', 'Members', 'Mode']} rows={(org.teams ?? []).map((tm) => [tm.name, tm.type, tm.businessUnitId, tm.memberUserIds?.length ?? 0, tm.mode])} />
      <SummaryTable
        columns={['Role', 'Security roles', 'Web roles', 'Table permissions']}
        rows={(org.roles ?? []).map((r) => [t(r.name, lang), r.dataverseSecurityRoles?.join(', '), r.webRoles?.join(', '), r.tablePermissions?.length ?? 0])}
      />
    </>
  );
}
