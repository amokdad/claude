import type { ReactNode } from 'react';
import { Badge, makeStyles, Text, tokens } from '@fluentui/react-components';

const useStyles = makeStyles({
  root: { display: 'flex', alignItems: 'flex-end', gap: tokens.spacingHorizontalL, flexWrap: 'wrap', rowGap: tokens.spacingVerticalM },
  text: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXXS, minWidth: 0, flex: '1 1 320px' },
  titleRow: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS },
  title: { margin: 0, letterSpacing: '-0.01em', lineHeight: tokens.lineHeightHero700 },
  sub: { color: tokens.colorNeutralForeground3, maxWidth: '72ch' },
  actions: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, flexWrap: 'wrap' },
});

/** Standard page title used by every tab. `stub` marks pages still waiting for their workstream. */
export function PageHeader({ title, subtitle, stub, actions }: { title: string; subtitle?: string; stub?: boolean; actions?: ReactNode }) {
  const s = useStyles();
  return (
    <div className={s.root}>
      <div className={s.text}>
        <div className={s.titleRow}>
          <Text as="h1" size={700} weight="semibold" className={s.title}>
            {title}
          </Text>
          {stub && (
            <Badge appearance="tint" color="warning">
              scaffold
            </Badge>
          )}
        </div>
        {subtitle && (
          <Text size={300} className={s.sub}>
            {subtitle}
          </Text>
        )}
      </div>
      {actions && <div className={s.actions}>{actions}</div>}
    </div>
  );
}
