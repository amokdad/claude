import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { SummaryTable } from '@/shared/SummaryTable';

/** Assignment, approvals, SLA/timers/calendars and actions. Owned by the Rules & SLA workstream. */
export function RulesSlaPage() {
  const { definition, lang } = useDefinition();
  const strategies = definition.assignmentStrategies ?? [];
  const policies = definition.sla?.policies ?? [];
  return (
    <>
      <PageHeader title={lang === 'ar' ? 'القواعد ومستوى الخدمة' : 'Rules & SLA'} subtitle={`${strategies.length} assignment strategies · ${definition.approvalPolicies?.length ?? 0} approval policies · ${policies.length} SLA policies`} stub />
      <SummaryTable columns={['Assignment strategy', 'Type', 'Team / user']} rows={strategies.map((a) => [a.name ?? a.id, a.type, a.teamId ?? a.userId])} />
      <SummaryTable columns={['SLA policy', 'Target', 'Calendar', 'Warnings']} rows={policies.map((p) => [p.name ?? p.id, p.target, p.calendarId, p.warnings?.map((w) => `${w.atPercent}%`).join(', ')])} />
    </>
  );
}
