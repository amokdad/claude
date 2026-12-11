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
  Text,
  tokens,
} from '@fluentui/react-components';
import { AddRegular, CloudDatabaseRegular, DeleteRegular, EditRegular, PlugConnectedRegular } from '@fluentui/react-icons';
import { PageHeader } from '@/shared/PageHeader';
import { EmptyState, LoadingState } from '@/shared/States';
import { useDefinition } from '@/state/DefinitionContext';
import { dataverseStore } from '@/features/data/useDataverse';
import { SitePicker } from './SitePicker';
import { AiSettingsCard } from '@/features/ai/AiSettingsCard';
import { ApiError, settingsApi, type EnvironmentInput, type EnvironmentView, type TestResult } from './settingsApi';

const L = {
  title: { en: 'Settings', ar: 'الإعدادات' },
  subtitle: {
    en: 'Dataverse environments (Entra ID app registration). Secrets are encrypted and never shown again.',
    ar: 'بيئات Dataverse (تسجيل تطبيق Entra ID). يتم تشفير الأسرار ولا تُعرض مرة أخرى.',
  },
  add: { en: 'Add environment', ar: 'إضافة بيئة' },
  edit: { en: 'Edit', ar: 'تعديل' },
  remove: { en: 'Delete', ar: 'حذف' },
  confirmRemove: { en: 'Confirm delete', ar: 'تأكيد الحذف' },
  test: { en: 'Test connection', ar: 'اختبار الاتصال' },
  save: { en: 'Save', ar: 'حفظ' },
  cancel: { en: 'Cancel', ar: 'إلغاء' },
  name: { en: 'Name (key)', ar: 'الاسم (المعرف)' },
  displayName: { en: 'Display name', ar: 'الاسم المعروض' },
  stage: { en: 'Stage (dev, test, prod)', ar: 'المرحلة (dev, test, prod)' },
  url: { en: 'Environment URL', ar: 'رابط البيئة' },
  tenantId: { en: 'Tenant ID', ar: 'معرف المستأجر' },
  clientId: { en: 'Client (application) ID', ar: 'معرف العميل (التطبيق)' },
  clientSecret: { en: 'Client secret', ar: 'سر العميل' },
  keepSecret: { en: 'Saved. Leave blank to keep it.', ar: 'محفوظ. اتركه فارغاً للإبقاء عليه.' },
  fromConfig: { en: 'From configuration (read-only here)', ar: 'من الإعدادات (للقراءة فقط هنا)' },
  saved: { en: 'Saved in this app', ar: 'محفوظ في التطبيق' },
  sample: { en: 'Offline sample', ar: 'عينة دون اتصال' },
  default: { en: 'Default', ar: 'افتراضي' },
  notConfigured: { en: 'Missing credentials', ar: 'بيانات الاعتماد ناقصة' },
  offline: { en: 'The API is not reachable. Start it with: cd api && dotnet run --project src/Vsd.Api', ar: 'لا يمكن الوصول إلى الواجهة البرمجية.' },
  newTitle: { en: 'New environment', ar: 'بيئة جديدة' },
} as const;

type Key = keyof typeof L;

const useStyles = makeStyles({
  list: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS, listStyleType: 'none', margin: 0, padding: 0 },
  row: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalM, flexWrap: 'wrap' },
  grow: { flex: 1, minWidth: '240px', display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXXS },
  meta: { color: tokens.colorNeutralForeground3 },
  form: { display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(280px, 1fr))', gap: tokens.spacingHorizontalM },
  actions: { display: 'flex', gap: tokens.spacingHorizontalS, flexWrap: 'wrap', marginBlockStart: tokens.spacingVerticalM },
});

const empty: EnvironmentInput = { name: '', displayName: '', stage: '', url: '', tenantId: '', clientId: '', clientSecret: '' };

export function SettingsPage() {
  const s = useStyles();
  const { lang } = useDefinition();
  const tr = (k: Key) => L[k][lang];

  const [items, setItems] = useState<EnvironmentView[]>();
  const [offline, setOffline] = useState(false);
  const [error, setError] = useState<string>();
  /** undefined = no form; '' = adding; otherwise the name being edited. */
  const [editing, setEditing] = useState<string>();
  const [form, setForm] = useState<EnvironmentInput>(empty);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({});
  const [busy, setBusy] = useState<'save' | 'test' | undefined>();
  const [testing, setTesting] = useState<string>();
  const [results, setResults] = useState<Record<string, TestResult>>({});
  const [confirm, setConfirm] = useState<string>();

  const load = useCallback(async () => {
    try {
      setItems(await settingsApi.list());
      setOffline(false);
    } catch {
      setOffline(true);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  /** Other tabs (Data, Org) reload the environment list next time they open. */
  const changed = async () => {
    dataverseStore.reset();
    await load();
  };

  const startAdd = () => {
    setEditing('');
    setForm(empty);
    setFieldErrors({});
    setResults((r) => {
      const next = { ...r };
      delete next[''];
      return next;
    });
  };
  const startEdit = (e: EnvironmentView) => {
    setEditing(e.name);
    setForm({
      name: e.name,
      displayName: e.displayName === e.name ? '' : e.displayName,
      stage: e.stage ?? '',
      url: e.url ?? '',
      tenantId: e.tenantId ?? '',
      clientId: e.clientId ?? '',
      clientSecret: '',
    });
    setFieldErrors({});
  };
  const close = () => {
    setEditing(undefined);
    setForm(empty);
    setFieldErrors({});
  };

  const save = async () => {
    setBusy('save');
    setError(undefined);
    try {
      if (editing) await settingsApi.update(editing, form);
      else await settingsApi.create(form);
      close();
      await changed();
    } catch (e) {
      if (e instanceof ApiError) {
        setFieldErrors(e.fieldErrors);
        if (!Object.keys(e.fieldErrors).length) setError(e.message);
      } else setError(String(e));
    } finally {
      setBusy(undefined);
    }
  };

  const testForm = async () => {
    setBusy('test');
    const key = editing ?? '';
    try {
      const r = await settingsApi.test({ ...form, name: editing || undefined });
      setResults((x) => ({ ...x, [key]: r }));
    } catch (e) {
      setResults((x) => ({ ...x, [key]: { ok: false, message: e instanceof Error ? e.message : String(e) } }));
    } finally {
      setBusy(undefined);
    }
  };

  const testSaved = async (name: string) => {
    setTesting(name);
    try {
      const r = await settingsApi.test({ name });
      setResults((x) => ({ ...x, [name]: r }));
    } catch (e) {
      setResults((x) => ({ ...x, [name]: { ok: false, message: e instanceof Error ? e.message : String(e) } }));
    } finally {
      setTesting(undefined);
    }
  };

  const remove = async (name: string) => {
    if (confirm !== name) {
      setConfirm(name);
      return;
    }
    setConfirm(undefined);
    try {
      await settingsApi.remove(name);
      if (editing === name) close();
      await changed();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const set = (k: keyof EnvironmentInput) => (_: unknown, d: { value: string }) => setForm((f) => ({ ...f, [k]: d.value }));
  const err = (k: string) => fieldErrors[k]?.[0];
  const result = (key: string) =>
    results[key] && (
      <MessageBar intent={results[key].ok ? 'success' : 'error'}>
        <MessageBarBody>
          {results[key].message}
          {results[key].ok && results[key].organizationId ? ` (Org ${results[key].organizationId})` : ''}
        </MessageBarBody>
      </MessageBar>
    );

  const sourceBadge = (e: EnvironmentView) =>
    e.source === 'settings' ? (
      <Badge appearance="tint" color="brand">{tr('saved')}</Badge>
    ) : e.source === 'sample' ? (
      <Badge appearance="tint">{tr('sample')}</Badge>
    ) : (
      <Badge appearance="outline">{tr('fromConfig')}</Badge>
    );

  const editor = editing !== undefined && (
    <Card aria-label={editing ? `${tr('edit')} ${editing}` : tr('newTitle')}>
      <Text weight="semibold">{editing ? `${tr('edit')}: ${editing}` : tr('newTitle')}</Text>
      <div className={s.form}>
        <Field label={tr('name')} required validationMessage={err('name')}>
          <Input value={form.name} onChange={set('name')} disabled={!!editing} placeholder="dev" />
        </Field>
        <Field label={tr('displayName')}>
          <Input value={form.displayName ?? ''} onChange={set('displayName')} placeholder="Development" />
        </Field>
        <Field label={tr('stage')}>
          <Input value={form.stage ?? ''} onChange={set('stage')} placeholder="dev" />
        </Field>
        <Field label={tr('url')} required validationMessage={err('url')}>
          <Input value={form.url} onChange={set('url')} placeholder="https://yourorg.crm.dynamics.com" dir="ltr" />
        </Field>
        <Field label={tr('tenantId')} validationMessage={err('tenantId')}>
          <Input value={form.tenantId ?? ''} onChange={set('tenantId')} placeholder="00000000-0000-0000-0000-000000000000" dir="ltr" />
        </Field>
        <Field label={tr('clientId')} required validationMessage={err('clientId')}>
          <Input value={form.clientId} onChange={set('clientId')} placeholder="00000000-0000-0000-0000-000000000000" dir="ltr" />
        </Field>
        <Field
          label={tr('clientSecret')}
          required={!editing}
          validationMessage={err('clientSecret')}
          hint={editing && items?.find((i) => i.name === editing)?.hasSecret ? tr('keepSecret') : undefined}
        >
          <Input
            type="password"
            autoComplete="new-password"
            value={form.clientSecret ?? ''}
            onChange={set('clientSecret')}
            placeholder={editing ? '••••••••' : ''}
            dir="ltr"
          />
        </Field>
      </div>
      {result(editing)}
      <div className={s.actions}>
        <Button appearance="primary" onClick={save} disabled={!!busy}>
          {busy === 'save' ? <Spinner size="tiny" /> : tr('save')}
        </Button>
        <Button icon={<PlugConnectedRegular />} onClick={testForm} disabled={!!busy}>
          {busy === 'test' ? <Spinner size="tiny" /> : tr('test')}
        </Button>
        <Button appearance="subtle" onClick={close}>
          {tr('cancel')}
        </Button>
      </div>
    </Card>
  );

  return (
    <>
      <PageHeader
        title={tr('title')}
        subtitle={tr('subtitle')}
        actions={
          <Button appearance="primary" icon={<AddRegular />} onClick={startAdd} disabled={offline}>
            {tr('add')}
          </Button>
        }
      />
      {offline && (
        <MessageBar intent="warning">
          <MessageBarBody>{tr('offline')}</MessageBarBody>
        </MessageBar>
      )}
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {editing === '' && editor}
      {!items && !offline && <LoadingState />}
      {items?.length === 0 && editing !== '' && (
        <Card>
          <EmptyState
            icon={<CloudDatabaseRegular />}
            title={lang === 'ar' ? 'لا توجد بيئات بعد' : 'No environments yet'}
            action={
              <Button appearance="primary" icon={<AddRegular />} onClick={startAdd} disabled={offline}>
                {tr('add')}
              </Button>
            }
          >
            {lang === 'ar'
              ? 'أضف بيئة Dataverse بتسجيل تطبيق Entra ID للتخطيط والنشر عليها.'
              : 'Add a Dataverse environment with an Entra ID app registration to plan and deploy to it.'}
          </EmptyState>
        </Card>
      )}
      <ul className={s.list} aria-label="Dataverse environments">
        {items?.map((e) => (
          <li key={e.name}>
            <Card>
              <div className={s.row}>
                <div className={s.grow}>
                  <div className={s.row}>
                    <Text weight="semibold">{e.displayName}</Text>
                    <Text className={s.meta}>{e.name}</Text>
                    {e.stage && <Badge appearance="outline">{e.stage}</Badge>}
                    {sourceBadge(e)}
                    {e.isDefault && <Badge color="success">{tr('default')}</Badge>}
                    {!e.isConfigured && <Badge color="warning">{tr('notConfigured')}</Badge>}
                  </div>
                  {e.source !== 'sample' && (
                    <Text size={200} className={s.meta} dir="ltr">
                      {[e.url, e.tenantId && `tenant ${e.tenantId}`, e.clientId && `client ${e.clientId}`, e.clientSecretMask && `secret ${e.clientSecretMask}`]
                        .filter(Boolean)
                        .join(' · ')}
                    </Text>
                  )}
                </div>
                <Button icon={<PlugConnectedRegular />} onClick={() => testSaved(e.name)} disabled={testing === e.name}>
                  {testing === e.name ? <Spinner size="tiny" /> : tr('test')}
                </Button>
                {e.editable && (
                  <>
                    <Button icon={<EditRegular />} onClick={() => startEdit(e)} aria-label={`${tr('edit')} ${e.name}`}>
                      {tr('edit')}
                    </Button>
                    <Button
                      icon={<DeleteRegular />}
                      appearance={confirm === e.name ? 'primary' : 'secondary'}
                      onClick={() => remove(e.name)}
                      aria-label={`${confirm === e.name ? tr('confirmRemove') : tr('remove')} ${e.name}`}
                    >
                      {confirm === e.name ? tr('confirmRemove') : tr('remove')}
                    </Button>
                  </>
                )}
              </div>
              {e.source !== 'sample' && e.isConfigured && <SitePicker env={e} lang={lang} onChanged={changed} />}
              {editing !== e.name && result(e.name)}
            </Card>
            {editing === e.name && editor}
          </li>
        ))}
      </ul>
      <AiSettingsCard />
    </>
  );
}
