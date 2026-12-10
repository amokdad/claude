import type { ReactElement } from 'react';
import { Badge, Button, Card, makeStyles, Spinner, Text, tokens } from '@fluentui/react-components';
import type { Lang } from '@/shared/i18n';
import type { DriftItem, DriftReport } from './dataverseApi';
import { ago } from './EnvironmentBar';

const useStyles = makeStyles({
  card: { flexShrink: 0 },
  row: { display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: tokens.spacingHorizontalS },
  list: { margin: 0, paddingInlineStart: tokens.spacingHorizontalL, display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXS },
  muted: { color: tokens.colorNeutralForeground3 },
});

const color = { error: 'danger', warning: 'warning', info: 'informative' } as const;

/** Sorted errors first, then warnings, then info. */
export function sortDrift(items: DriftItem[]): DriftItem[] {
  const rank = { error: 0, warning: 1, info: 2 } as const;
  return [...items].sort((a, b) => rank[a.severity] - rank[b.severity] || a.target.localeCompare(b.target));
}

/** Compares the design with the selected environment and lists what differs. */
export function DriftCard(props: {
  report?: DriftReport;
  busy: boolean;
  disabled: boolean;
  lang: Lang;
  area: 'data' | 'org';
  onCheck: () => void;
  icon?: ReactElement;
}) {
  const s = useStyles();
  const ar = props.lang === 'ar';
  const items = sortDrift((props.report?.items ?? []).filter((i) => i.area === props.area));
  const problems = items.filter((i) => i.severity !== 'info').length;
  return (
    <Card className={s.card} aria-label={ar ? 'الانحراف' : 'Drift'}>
      <div className={s.row}>
        <Text as="h3" weight="semibold">
          {ar ? 'مقارنة مع البيئة' : 'Compare with environment'}
        </Text>
        {props.report && (
          <Badge appearance="tint" color={problems ? 'warning' : 'success'}>
            {problems ? `${problems} ${ar ? 'للمراجعة' : 'to review'}` : ar ? 'لا انحراف' : 'no drift'}
          </Badge>
        )}
        <span style={{ flex: 1 }} />
        <Button size="small" icon={props.busy ? <Spinner size="tiny" /> : props.icon} disabled={props.disabled || props.busy} onClick={props.onCheck}>
          {ar ? 'فحص الانحراف' : 'Check drift'}
        </Button>
      </div>
      {!props.report ? (
        <Text size={200} className={s.muted}>
          {ar
            ? 'يقارن الكائنات المرتبطة بما هو موجود فعلاً، ويتحقق من أن الكائنات المملوكة لا تتعارض.'
            : 'Checks that bound objects still exist with the shape the design expects, and that owned objects do not collide with existing ones.'}
        </Text>
      ) : items.length === 0 ? (
        <Text size={200} className={s.muted}>
          {ar ? 'التصميم يطابق البيئة.' : `The design matches ${props.report.environment} (synced ${ago(props.report.syncedAt)}).`}
        </Text>
      ) : (
        <ul className={s.list}>
          {items.map((i, n) => (
            <li key={`${i.code}-${i.target}-${n}`}>
              <Badge appearance="tint" size="small" color={color[i.severity]}>
                {i.severity}
              </Badge>{' '}
              <code>{i.target}</code> <Text size={200}>{i.message}</Text>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}
