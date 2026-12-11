import { useEffect, useState } from 'react';
import { Link, makeStyles, MessageBar, MessageBarBody, Text, tokens } from '@fluentui/react-components';
import { GlobeRegular } from '@fluentui/react-icons';
import { settingsApi, type EnvironmentView } from './settingsApi';

const useStyles = makeStyles({
  row: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, flexWrap: 'wrap' },
  icon: { color: tokens.colorBrandForeground1 },
  list: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXS },
});

/**
 * Read-only view of the Power Pages site each Dataverse environment publishes portal content to.
 * The choice itself is made in Settings. With `environment`, only that Dataverse environment is shown.
 */
export function ChosenSite({ environment, lang }: { environment?: string; lang: 'en' | 'ar' }) {
  const s = useStyles();
  const ar = lang === 'ar';
  const [envs, setEnvs] = useState<EnvironmentView[]>();

  useEffect(() => {
    let live = true;
    settingsApi
      .list()
      .then((list) => live && setEnvs(list.filter((e) => e.source !== 'sample' && e.isConfigured)))
      .catch(() => live && setEnvs([]));
    return () => {
      live = false;
    };
  }, []);

  if (!envs) return null;
  const shown = environment ? envs.filter((e) => e.name.toLowerCase() === environment.toLowerCase()) : envs;
  const settings = (
    <Link href="/settings">{ar ? 'اختر الموقع من الإعدادات' : 'Choose the site in Settings'}</Link>
  );
  if (!shown.length) {
    return environment ? null : (
      <Text size={200}>
        {ar ? 'لا توجد بيئة Dataverse متصلة بعد. ' : 'No Dataverse environment is connected yet. '}
        <Link href="/settings">{ar ? 'اربط بيئة من الإعدادات' : 'Connect one in Settings'}</Link>
      </Text>
    );
  }
  const unset = shown.filter((e) => !e.powerPagesSiteId);
  return (
    <div className={s.list} aria-label={ar ? 'موقع Power Pages' : 'Power Pages site'}>
      {shown
        .filter((e) => e.powerPagesSiteId)
        .map((e) => (
          <div key={e.name} className={s.row}>
            <GlobeRegular className={s.icon} />
            <Text size={200}>
              {ar ? 'موقع Power Pages' : 'Power Pages site'}
              {environment ? '' : ` (${e.displayName})`}:{' '}
              <Text size={200} weight="semibold">
                {e.powerPagesSiteName ?? e.powerPagesSiteId}
              </Text>
            </Text>
            <Link href="/settings">{ar ? 'تغيير' : 'Change'}</Link>
          </div>
        ))}
      {unset.length > 0 && (
        <MessageBar intent="warning" layout="multiline">
          <MessageBarBody>
            {ar
              ? `لم يتم اختيار موقع Power Pages لـ ${unset.map((e) => e.displayName).join('، ')}، لذلك لن تُنشر صفحات البوابة ونماذجها. `
              : `No Power Pages site is chosen for ${unset.map((e) => e.displayName).join(', ')}, so portal pages and forms are not published there. `}
            {settings}
          </MessageBarBody>
        </MessageBar>
      )}
    </div>
  );
}
