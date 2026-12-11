import { useNavigate } from 'react-router';
import { Badge, Button, makeStyles, Table, TableBody, TableCell, TableHeader, TableHeaderCell, TableRow, Text, tokens } from '@fluentui/react-components';
import { EditRegular } from '@fluentui/react-icons';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { t } from '@/shared/i18n';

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
  muted: { color: tokens.colorNeutralForeground3 },
});

const CATEGORY: Record<string, { en: string; ar: string; color: 'brand' | 'warning' | 'success' | 'danger' | 'informative' }> = {
  open: { en: 'Open', ar: 'مفتوح', color: 'brand' },
  pending: { en: 'Waiting on applicant', ar: 'بانتظار مقدم الطلب', color: 'warning' },
  closedSuccess: { en: 'Closed, success', ar: 'مغلق بنجاح', color: 'success' },
  closedFailure: { en: 'Closed, rejected', ar: 'مغلق بالرفض', color: 'danger' },
  cancelled: { en: 'Cancelled', ar: 'ملغى', color: 'informative' },
};

/**
 * Wizard step "Statuses". Shows the status model and which steps set each status.
 * Editing happens in the Journey page's statuses panel; when the standalone StatusesEditor
 * (journey/StatusPanel.tsx) lands, mount it here in place of the read-only table.
 */
export function StatusesPage() {
  const s = useStyles();
  const { definition: d, lang } = useDefinition();
  const navigate = useNavigate();
  const ar = lang === 'ar';
  const L = (en: string, arText: string) => (ar ? arText : en);
  const statuses = d.journey.statusModel ?? [];

  return (
    <>
      <PageHeader
        title={L('Statuses', 'الحالات')}
        subtitle={L(
          'The statuses a case moves through. Each step sets one, the applicant sees the visible ones on the portal, and staff see all of them in Dynamics.',
          'الحالات التي يمر بها الطلب. تحدد كل خطوة حالة، ويرى مقدم الطلب الحالات الظاهرة في البوابة، ويرى الموظف جميعها في Dynamics.',
        )}
        actions={
          <Button appearance="primary" icon={<EditRegular />} onClick={() => navigate('/journey?panel=statuses')}>
            {L('Edit statuses', 'تعديل الحالات')}
          </Button>
        }
      />
      <div className={s.card}>
        {statuses.length === 0 ? (
          <Text className={s.muted}>{L('No statuses yet. Add them from Edit statuses, or ask AI to suggest some.', 'لا توجد حالات بعد. أضفها من تعديل الحالات أو اطلب من المساعد اقتراحها.')}</Text>
        ) : (
          <Table size="small">
            <TableHeader>
              <TableRow>
                <TableHeaderCell>{L('Status', 'الحالة')}</TableHeaderCell>
                <TableHeaderCell>{L('Arabic', 'بالعربية')}</TableHeaderCell>
                <TableHeaderCell>{L('Kind', 'النوع')}</TableHeaderCell>
                <TableHeaderCell>{L('Applicant sees it', 'يراها مقدم الطلب')}</TableHeaderCell>
                <TableHeaderCell>{L('Set by steps', 'تحددها الخطوات')}</TableHeaderCell>
              </TableRow>
            </TableHeader>
            <TableBody>
              {statuses.map((st) => {
                const cat = CATEGORY[st.category ?? 'open'];
                const steps = d.journey.steps.filter((x) => x.status === st.id);
                return (
                  <TableRow key={st.id}>
                    <TableCell>{st.label.en}</TableCell>
                    <TableCell dir="rtl">{st.label.ar ?? '—'}</TableCell>
                    <TableCell>
                      <Badge appearance="tint" color={cat.color}>
                        {ar ? cat.ar : cat.en}
                      </Badge>
                    </TableCell>
                    <TableCell>{st.visibleToApplicant ? L('Yes', 'نعم') : L('No', 'لا')}</TableCell>
                    <TableCell>{steps.map((x) => t(x.name, lang)).join(', ') || '—'}</TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        )}
      </div>
    </>
  );
}
