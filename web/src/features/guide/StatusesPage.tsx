import { makeStyles, tokens } from '@fluentui/react-components';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { StatusesEditor } from '@/features/journey/StatusPanel';

const useStyles = makeStyles({
  card: {
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalM,
    padding: tokens.spacingHorizontalL,
    background: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusXLarge,
    boxShadow: tokens.shadow2,
    maxWidth: '1100px',
  },
});

/** Wizard step "Statuses": the journey's status editor, standalone. */
export function StatusesPage() {
  const s = useStyles();
  const { lang } = useDefinition();
  const ar = lang === 'ar';
  return (
    <>
      <PageHeader
        title={ar ? 'الحالات' : 'Statuses'}
        subtitle={
          ar
            ? 'الحالات التي يمر بها الطلب. تحدد كل خطوة حالة، ويرى مقدم الطلب الحالات الظاهرة في البوابة، ويرى الموظف جميعها في Dynamics.'
            : 'The statuses a case moves through. Each step sets one, the applicant sees the visible ones on the portal, and staff see all of them in Dynamics.'
        }
      />
      <div className={s.card}>
        <StatusesEditor />
      </div>
    </>
  );
}
