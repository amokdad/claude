import { useCallback, useEffect, useState } from 'react';
import { Button, Field, makeStyles, Select, Spinner, Text, tokens } from '@fluentui/react-components';
import { ArrowClockwiseRegular, GlobeRegular } from '@fluentui/react-icons';
import { settingsApi, type EnvironmentView, type PowerPagesSite } from './settingsApi';

const useStyles = makeStyles({
  row: { display: 'flex', alignItems: 'end', gap: tokens.spacingHorizontalS, flexWrap: 'wrap', marginBlockStart: tokens.spacingVerticalS },
  icon: { alignSelf: 'center', fontSize: '20px', color: tokens.colorBrandForeground1 },
  select: { minInlineSize: '260px' },
  meta: { color: tokens.colorNeutralForeground3, alignSelf: 'center' },
});

/** Power Pages site that Deploy publishes portal pages and forms to, for one connected environment. */
export function SitePicker({ env, lang, onChanged }: { env: EnvironmentView; lang: 'en' | 'ar'; onChanged: () => void }) {
  const s = useStyles();
  const ar = lang === 'ar';
  const [sites, setSites] = useState<PowerPagesSite[]>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  const load = useCallback(async () => {
    setBusy(true);
    setError(undefined);
    try {
      setSites(await settingsApi.sites(env.name));
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  }, [env.name]);

  useEffect(() => {
    void load();
  }, [load]);

  const choose = async (id: string) => {
    setBusy(true);
    setError(undefined);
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

  // Keep the saved choice visible even when it is no longer in the environment's list.
  const chosen = env.powerPagesSiteId ?? '';
  const options = sites ?? [];
  const missing = chosen && !options.some((x) => x.id === chosen);

  return (
    <div className={s.row}>
      <GlobeRegular className={s.icon} />
      <Field
        label={ar ? 'موقع Power Pages الذي ينشر إليه النشر' : 'Power Pages site that Deploy publishes to'}
        validationState={error ? 'error' : !chosen && sites ? 'warning' : 'none'}
        validationMessage={
          error ??
          (!chosen && sites
            ? sites.length
              ? ar ? 'لم يتم اختيار موقع: لن يُنشر محتوى البوابة.' : 'No site chosen: portal pages and forms are not published.'
              : ar ? 'لا توجد مواقع Power Pages في هذه البيئة.' : 'This environment has no Power Pages sites yet.'
            : undefined)
        }
      >
        <Select
          className={s.select}
          aria-label={`Power Pages site for ${env.name}`}
          value={chosen}
          onChange={(_, d) => choose(d.value)}
          disabled={busy || (!sites && !chosen)}
        >
          <option value="">{sites ? (ar ? '(لا شيء)' : '(none)') : busy ? (ar ? 'جارٍ التحميل…' : 'Loading…') : ar ? '(غير محدد)' : '(not chosen)'}</option>
          {missing && <option value={chosen}>{env.powerPagesSiteName ?? chosen}</option>}
          {options.map((x) => (
            <option key={x.id} value={x.id}>
              {x.name}
              {x.model === 'standard' ? (ar ? ' (النموذج القياسي)' : ' (standard model)') : ''}
            </option>
          ))}
        </Select>
      </Field>
      <Button icon={<ArrowClockwiseRegular />} onClick={load} disabled={busy} aria-label={ar ? 'تحديث قائمة المواقع' : 'Reload sites'} />
      {busy && <Spinner size="tiny" />}
      {sites && (
        <Text size={200} className={s.meta}>
          {ar ? `${sites.length} موقع` : `${sites.length} site${sites.length === 1 ? '' : 's'}`}
        </Text>
      )}
    </div>
  );
}
