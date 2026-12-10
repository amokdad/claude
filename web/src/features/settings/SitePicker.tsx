import { useState } from 'react';
import { Button, makeStyles, Select, Spinner, Text, tokens } from '@fluentui/react-components';
import { GlobeRegular } from '@fluentui/react-icons';
import { settingsApi, type EnvironmentView, type PowerPagesSite } from './settingsApi';

const useStyles = makeStyles({
  row: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, flexWrap: 'wrap', marginBlockStart: tokens.spacingVerticalS },
  meta: { color: tokens.colorNeutralForeground3 },
});

/** Power Pages site Deploy publishes portal pages and forms to, for one saved environment. */
export function SitePicker({ env, lang, onChanged }: { env: EnvironmentView; lang: 'en' | 'ar'; onChanged: () => void }) {
  const s = useStyles();
  const ar = lang === 'ar';
  const [sites, setSites] = useState<PowerPagesSite[]>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  const load = async () => {
    setBusy(true);
    setError(undefined);
    try {
      setSites(await settingsApi.sites(env.name));
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const choose = async (id: string) => {
    setBusy(true);
    try {
      const site = sites?.find((x) => x.id === id);
      await settingsApi.setSite(env.name, { siteId: id || null, siteName: site?.name });
      onChanged();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className={s.row}>
      <GlobeRegular />
      <Text size={200}>{ar ? 'موقع Power Pages:' : 'Power Pages site:'}</Text>
      {sites ? (
        <Select aria-label={`Power Pages site for ${env.name}`} value={env.powerPagesSiteId ?? ''} onChange={(_, d) => choose(d.value)} disabled={busy}>
          <option value="">{ar ? '(لا شيء)' : '(none)'}</option>
          {sites.map((x) => (
            <option key={x.id} value={x.id}>
              {x.name}
              {x.model === 'standard' ? ' (standard model)' : ''}
            </option>
          ))}
        </Select>
      ) : (
        <>
          <Text size={200} weight="semibold">
            {env.powerPagesSiteName ?? (ar ? 'غير محدد' : 'not chosen')}
          </Text>
          <Button size="small" onClick={load} disabled={busy}>
            {ar ? 'اختيار موقع' : 'Choose site'}
          </Button>
        </>
      )}
      {busy && <Spinner size="tiny" />}
      {error && (
        <Text size={200} className={s.meta}>
          {error}
        </Text>
      )}
    </div>
  );
}
