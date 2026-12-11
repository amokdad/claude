import type { ReactElement, ReactNode } from 'react';
import { makeStyles, mergeClasses, Spinner, Text, tokens } from '@fluentui/react-components';

const useStyles = makeStyles({
  empty: {
    display: 'flex',
    flexDirection: 'column',
    alignItems: 'center',
    justifyContent: 'center',
    textAlign: 'center',
    gap: tokens.spacingVerticalS,
    paddingBlock: tokens.spacingVerticalXXL,
    paddingInline: tokens.spacingHorizontalL,
    color: tokens.colorNeutralForeground3,
  },
  icon: {
    display: 'grid',
    placeItems: 'center',
    width: '48px',
    height: '48px',
    borderRadius: tokens.borderRadiusXLarge,
    background: tokens.colorBrandBackground2,
    color: tokens.colorBrandForeground1,
    fontSize: '24px',
    marginBlockEnd: tokens.spacingVerticalXS,
  },
  title: { color: tokens.colorNeutralForeground1 },
  body: { maxWidth: '42ch' },
  loading: { display: 'flex', justifyContent: 'center', paddingBlock: tokens.spacingVerticalXXL },
});

/** Friendly placeholder for a panel with nothing in it yet, with an optional next action. */
export function EmptyState({ icon, title, children, action, className }: { icon?: ReactElement; title: string; children?: ReactNode; action?: ReactNode; className?: string }) {
  const s = useStyles();
  return (
    <div className={mergeClasses(s.empty, className)}>
      {icon && (
        <span className={s.icon} aria-hidden="true">
          {icon}
        </span>
      )}
      <Text weight="semibold" size={400} className={s.title}>
        {title}
      </Text>
      {children && (
        <Text size={300} className={s.body}>
          {children}
        </Text>
      )}
      {action}
    </div>
  );
}

/** Centered spinner for a panel that is fetching its data. */
export function LoadingState({ label }: { label?: string }) {
  const s = useStyles();
  return (
    <div className={s.loading}>
      <Spinner size="small" label={label} />
    </div>
  );
}
