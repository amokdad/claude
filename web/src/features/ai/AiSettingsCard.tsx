import { useCallback, useEffect, useState } from 'react';
import {
  Badge,
  Button,
  Card,
  Field,
  Input,
  makeStyles,
  MessageBar,
  MessageBarBody,
  Spinner,
  Switch,
  Text,
  tokens,
} from '@fluentui/react-components';
import { DeleteRegular, PlugConnectedRegular, SparkleRegular } from '@fluentui/react-icons';
import { useDefinition } from '@/state/DefinitionContext';
import { aiApi, AiError, type AiSettingsInput, type AiSettingsView } from './aiApi';
import { useAi } from './AiContext';

const T = {
  title: { en: 'AI assistant (Azure OpenAI)', ar: 'المساعد الذكي (Azure OpenAI)' },
  subtitle: {
    en: 'Optional. With AI on, every page gets an "Ask AI" panel that proposes changes for you to preview and apply. Without it the designer works exactly the same.',
    ar: 'اختياري. عند تفعيله تحصل كل صفحة على لوحة "اسأل الذكاء الاصطناعي" تقترح تغييرات تعاينها وتطبقها. بدونه يعمل المصمم كما هو تماماً.',
  },
  endpoint: { en: 'Endpoint URL', ar: 'عنوان نقطة النهاية' },
  endpointHint: { en: 'e.g. https://my-resource.openai.azure.com', ar: 'مثال: https://my-resource.openai.azure.com' },
  deployment: { en: 'Deployment (model) name', ar: 'اسم النشر (النموذج)' },
  apiVersion: { en: 'API version', ar: 'إصدار الواجهة البرمجية' },
  apiKey: { en: 'API key', ar: 'مفتاح الواجهة البرمجية' },
  keepKey: { en: 'Saved and encrypted. Leave blank to keep it.', ar: 'محفوظ ومشفر. اتركه فارغاً للإبقاء عليه.' },
  keyUnreadable: {
    en: 'The saved key can no longer be decrypted on this machine. Enter it again.',
    ar: 'لا يمكن فك تشفير المفتاح المحفوظ على هذا الجهاز. أدخله مرة أخرى.',
  },
  enabled: { en: 'Use AI in the designer', ar: 'استخدام الذكاء الاصطناعي في المصمم' },
  save: { en: 'Save', ar: 'حفظ' },
  test: { en: 'Test connection', ar: 'اختبار الاتصال' },
  remove: { en: 'Remove', ar: 'إزالة' },
  confirmRemove: { en: 'Confirm remove', ar: 'تأكيد الإزالة' },
  saved: { en: 'Saved.', ar: 'تم الحفظ.' },
  on: { en: 'On', ar: 'مفعّل' },
  off: { en: 'Off', ar: 'غير مفعّل' },
  fromConfig: { en: 'From configuration', ar: 'من الإعدادات' },
} as const;

const useStyles = makeStyles({
  card: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalM },
  head: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, flexWrap: 'wrap' },
  sub: { color: tokens.colorNeutralForeground3, maxWidth: '80ch' },
  form: { display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(260px, 1fr))', gap: tokens.spacingHorizontalM },
  actions: { display: 'flex', gap: tokens.spacingHorizontalS, flexWrap: 'wrap', alignItems: 'center' },
});

const blank: AiSettingsInput = { endpoint: '', deployment: '', apiVersion: '', apiKey: '', enabled: true };

/** Settings section for the optional Azure OpenAI connection. The key is write-only. */
export function AiSettingsCard() {
  const s = useStyles();
  const { lang } = useDefinition();
  const ai = useAi();
  const tr = (k: keyof typeof T) => T[k][lang];
  const [view, setView] = useState<AiSettingsView>();
  const [form, setForm] = useState<AiSettingsInput>(blank);
  const [offline, setOffline] = useState(false);
  const [busy, setBusy] = useState<'save' | 'test' | 'remove'>();
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({});
  const [message, setMessage] = useState<{ ok: boolean; text: string }>();
  const [confirm, setConfirm] = useState(false);

  const fill = (v: AiSettingsView) => {
    setView(v);
    setForm({ endpoint: v.endpoint ?? '', deployment: v.deployment ?? '', apiVersion: v.apiVersion ?? '', apiKey: '', enabled: v.enabled });
  };

  const load = useCallback(async () => {
    try {
      fill(await aiApi.getSettings());
      setOffline(false);
    } catch {
      setOffline(true);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const run = async (kind: 'save' | 'test' | 'remove', fn: () => Promise<void>) => {
    setBusy(kind);
    setMessage(undefined);
    setFieldErrors({});
    try {
      await fn();
    } catch (e) {
      if (e instanceof AiError && Object.keys(e.fields).length) setFieldErrors(e.fields);
      else setMessage({ ok: false, text: e instanceof Error ? e.message : String(e) });
    } finally {
      setBusy(undefined);
    }
  };

  const save = () =>
    run('save', async () => {
      fill(await aiApi.saveSettings(form));
      setMessage({ ok: true, text: tr('saved') });
      await ai.refresh();
    });

  const test = () =>
    run('test', async () => {
      const r = await aiApi.test(form.endpoint.trim() ? form : undefined);
      setMessage({ ok: r.ok, text: r.message });
    });

  const remove = () => {
    if (!confirm) {
      setConfirm(true);
      return;
    }
    setConfirm(false);
    void run('remove', async () => {
      await aiApi.deleteSettings();
      await load();
      await ai.refresh();
    });
  };

  const set = (k: keyof AiSettingsInput) => (_: unknown, d: { value: string }) => setForm((f) => ({ ...f, [k]: d.value }));
  const err = (k: string) => fieldErrors[k]?.[0];

  if (offline) return null; // the page already says the API is not reachable

  return (
    <Card className={s.card} aria-label={tr('title')}>
      <div className={s.head}>
        <SparkleRegular />
        <Text weight="semibold" size={400}>
          {tr('title')}
        </Text>
        {view && (
          <Badge appearance="tint" color={view.configured ? 'success' : 'informative'}>
            {view.configured ? tr('on') : tr('off')}
          </Badge>
        )}
        {view?.source === 'configuration' && <Badge appearance="outline">{tr('fromConfig')}</Badge>}
      </div>
      <Text size={200} className={s.sub}>
        {tr('subtitle')}
      </Text>
      {!view ? (
        <Spinner size="tiny" />
      ) : (
        <>
          <div className={s.form}>
            <Field label={tr('endpoint')} required validationMessage={err('endpoint')} hint={tr('endpointHint')}>
              <Input value={form.endpoint} onChange={set('endpoint')} placeholder="https://my-resource.openai.azure.com" dir="ltr" />
            </Field>
            <Field label={tr('deployment')} required validationMessage={err('deployment')}>
              <Input value={form.deployment} onChange={set('deployment')} placeholder="gpt-4.1" dir="ltr" />
            </Field>
            <Field label={tr('apiVersion')} validationMessage={err('apiVersion')}>
              <Input value={form.apiVersion ?? ''} onChange={set('apiVersion')} placeholder="2024-10-21" dir="ltr" />
            </Field>
            <Field
              label={tr('apiKey')}
              required={!view.hasKey}
              validationMessage={err('apiKey') ?? (view.keyUnreadable ? tr('keyUnreadable') : undefined)}
              hint={view.hasKey && !view.keyUnreadable ? tr('keepKey') : undefined}
            >
              <Input
                type="password"
                autoComplete="new-password"
                value={form.apiKey ?? ''}
                onChange={set('apiKey')}
                placeholder={view.hasKey ? (view.keyMask ?? '••••••••') : ''}
                dir="ltr"
              />
            </Field>
          </div>
          <Switch
            checked={form.enabled !== false}
            onChange={(_, d) => setForm((f) => ({ ...f, enabled: d.checked }))}
            label={tr('enabled')}
          />
          {message && (
            <MessageBar intent={message.ok ? 'success' : 'error'}>
              <MessageBarBody>{message.text}</MessageBarBody>
            </MessageBar>
          )}
          <div className={s.actions}>
            <Button appearance="primary" onClick={save} disabled={!!busy}>
              {busy === 'save' ? <Spinner size="tiny" /> : tr('save')}
            </Button>
            <Button icon={<PlugConnectedRegular />} onClick={test} disabled={!!busy}>
              {busy === 'test' ? <Spinner size="tiny" /> : tr('test')}
            </Button>
            {view.source === 'settings' && view.hasKey && (
              <Button icon={<DeleteRegular />} appearance={confirm ? 'primary' : 'subtle'} onClick={remove} disabled={!!busy}>
                {confirm ? tr('confirmRemove') : tr('remove')}
              </Button>
            )}
          </div>
        </>
      )}
    </Card>
  );
}
