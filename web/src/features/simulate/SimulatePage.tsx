import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';

/** Step-through simulation of a case against the definition. Owned by the Simulate workstream. */
export function SimulatePage() {
  const { lang } = useDefinition();
  return <PageHeader title={lang === 'ar' ? 'المحاكاة' : 'Simulate'} subtitle="Run a test case through the journey" stub />;
}
