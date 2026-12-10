import type { ReactNode } from 'react';
import { Badge, makeStyles, Text, tokens } from '@fluentui/react-components';

const useStyles = makeStyles({
  root: { display: 'flex', alignItems: 'baseline', gap: tokens.spacingHorizontalM, flexWrap: 'wrap' },
  sub: { color: tokens.colorNeutralForeground3 },
});

/** Standard page title used by every tab. `stub` marks pages still waiting for their workstream. */
export function PageHeader({ title, subtitle, stub, actions }: { title: string; subtitle?: string; stub?: boolean; actions?: ReactNode }) {
  const s = useStyles();
  return (
    <div className={s.root}>
      <Text as="h1" size={600} weight="semibold">
        {title}
      </Text>
      {stub && <Badge appearance="tint" color="warning">scaffold</Badge>}
      {subtitle && <Text className={s.sub}>{subtitle}</Text>}
      <span style={{ flex: 1 }} />
      {actions}
    </div>
  );
}
