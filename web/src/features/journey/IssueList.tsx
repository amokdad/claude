import { MessageBar, MessageBarBody, makeStyles, tokens } from '@fluentui/react-components';
import type { Lang } from '@/shared/i18n';
import type { JourneyIssue } from './validate';

const useStyles = makeStyles({
  list: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXXS, marginBlock: tokens.spacingVerticalXS },
  item: { cursor: 'pointer' },
});

/** Validation messages; clicking one selects the offending step or transition. */
export function IssueList({
  issues,
  onPick,
  limit,
}: {
  issues: JourneyIssue[];
  lang: Lang;
  onPick?: (issue: JourneyIssue) => void;
  limit?: number;
}) {
  const s = useStyles();
  if (!issues.length) return null;
  const shown = limit ? issues.slice(0, limit) : issues;
  return (
    <div className={s.list} data-testid="journey-issues">
      {shown.map((i, n) => (
        <MessageBar
          key={`${i.code}-${n}`}
          intent={i.severity === 'error' ? 'error' : 'warning'}
          className={onPick ? s.item : undefined}
          onClick={onPick ? () => onPick(i) : undefined}
        >
          <MessageBarBody>{i.message}</MessageBarBody>
        </MessageBar>
      ))}
    </div>
  );
}
