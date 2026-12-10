import type { ReactNode } from 'react';
import { Badge, Button, Dropdown, makeStyles, MessageBar, MessageBarBody, Option, Spinner, Text, tokens } from '@fluentui/react-components';
import { ArrowSyncRegular } from '@fluentui/react-icons';
import type { Lang } from '@/shared/i18n';
import { dataverseStore, type DataverseState } from './useDataverse';

const useStyles = makeStyles({
  bar: {
    flexShrink: 0,
    display: 'flex',
    alignItems: 'center',
    flexWrap: 'wrap',
    gap: tokens.spacingHorizontalM,
    padding: `${tokens.spacingVerticalS} ${tokens.spacingHorizontalM}`,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusMedium,
    background: tokens.colorNeutralBackground1,
  },
  dot: { width: '8px', height: '8px', borderRadius: '50%', background: tokens.colorPaletteGreenForeground1 },
  muted: { color: tokens.colorNeutralForeground3 },
  spacer: { flex: 1 },
});

export function ago(iso: string | undefined, now = Date.now()): string {
  if (!iso) return '';
  const mins = Math.max(0, Math.round((now - new Date(iso).getTime()) / 60000));
  return mins < 1 ? 'just now' : mins < 60 ? `${mins} min ago` : `${Math.round(mins / 60)} h ago`;
}

/** Environment picker + connection status + resync. Shared by the Data and Org tabs. */
export function EnvironmentBar({ dv, lang, children }: { dv: DataverseState; lang: Lang; children?: ReactNode }) {
  const s = useStyles();
  const ar = lang === 'ar';
  if (dv.offline)
    return (
      <MessageBar intent="warning">
        <MessageBarBody>
          {ar
            ? 'لا يمكن الوصول إلى الواجهة البرمجية. يتم عرض التصميم فقط.'
            : 'The API is not reachable, so no Dataverse environment is connected. Showing the design only.'}
        </MessageBarBody>
      </MessageBar>
    );

  const envs = dv.status?.environments ?? [];
  const current = envs.find((e) => e.name === dv.environment);
  return (
    <>
      <div className={s.bar} role="region" aria-label={ar ? 'البيئة' : 'Environment'}>
        <span className={s.dot} aria-hidden />
        <Dropdown
          aria-label={ar ? 'البيئة' : 'Environment'}
          size="small"
          value={current?.displayName ?? ''}
          selectedOptions={dv.environment ? [dv.environment] : []}
          onOptionSelect={(_, d) => d.optionValue && void dataverseStore.select(d.optionValue)}
        >
          {envs.map((e) => (
            <Option key={e.name} value={e.name} text={e.displayName} disabled={!e.isConfigured}>
              {e.displayName}
              {e.stage ? ` · ${e.stage}` : ''}
            </Option>
          ))}
        </Dropdown>
        {current?.kind === 'sample' && <Badge appearance="tint" color="informative">{ar ? 'بيانات تجريبية' : 'sample data'}</Badge>}
        <Text size={200} className={s.muted}>
          {[current?.url, dv.catalog ? `${dv.catalog.summary.tables} ${ar ? 'جدول مقروء' : 'tables read'}` : undefined, dv.catalog ? `${ar ? 'تمت المزامنة' : 'synced'} ${ago(dv.catalog.summary.syncedAt)}` : undefined]
            .filter(Boolean)
            .join(' · ')}
        </Text>
        <span className={s.spacer} />
        {children}
        <Button
          size="small"
          icon={dv.busy.sync ? <Spinner size="tiny" /> : <ArrowSyncRegular />}
          disabled={!dv.environment || dv.busy.sync}
          onClick={() => void Promise.all([dataverseStore.sync(), dataverseStore.loadOrg()])}
        >
          {ar ? 'إعادة المزامنة' : 'Resync'}
        </Button>
      </div>
      {dv.error && (
        <MessageBar intent="error">
          <MessageBarBody>{dv.error}</MessageBarBody>
        </MessageBar>
      )}
    </>
  );
}
