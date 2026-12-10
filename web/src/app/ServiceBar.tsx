import { useEffect, useState } from 'react';
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Field,
  Input,
  makeStyles,
  MessageBar,
  MessageBarBody,
  Select,
  Spinner,
  Text,
  tokens,
} from '@fluentui/react-components';
import { AddRegular, SaveRegular } from '@fluentui/react-icons';
import { SaveError, useDefinition } from '@/state/DefinitionContext';
import { toServiceId } from '@/state/newService';
import { t } from '@/shared/i18n';

const useStyles = makeStyles({
  root: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS },
  select: { minWidth: '200px' },
  form: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalM },
  status: { color: tokens.colorNeutralForeground3 },
});

const L = (lang: 'en' | 'ar', en: string, ar: string) => (lang === 'ar' ? ar : en);

/** Header controls: pick the service being designed, create a new one, save the open version. */
export function ServiceBar({ onError }: { onError: (message: string | undefined) => void }) {
  const s = useStyles();
  const { definition, services, source, dirty, lang, open, create, save } = useDefinition();
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState<string>();
  const [dialog, setDialog] = useState(false);
  const [nameEn, setNameEn] = useState('');
  const [nameAr, setNameAr] = useState('');
  const [code, setCode] = useState('');
  const [error, setError] = useState<string>();

  const online = source === 'api';
  const stored = services.some((x) => x.key === definition.metadata.id);
  const id = toServiceId(nameEn);

  // Connected with nothing stored yet: offer to create the first service.
  useEffect(() => {
    if (online && services.length === 0 && !stored) setDialog(true);
  }, [online, services.length, stored]);

  const run = async (fn: () => Promise<void>) => {
    setBusy(true);
    onError(undefined);
    try {
      await fn();
    } catch (e) {
      onError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const doSave = () =>
    run(async () => {
      const issues = await save();
      const warnings = issues.length;
      setStatus(L(lang, `Saved v${definition.versioning.version}${warnings ? ` (${warnings} warnings)` : ''}`, `تم الحفظ v${definition.versioning.version}`));
    });

  const doOpen = (key: string) => {
    if (dirty && !window.confirm(L(lang, 'Discard unsaved changes?', 'تجاهل التغييرات غير المحفوظة؟'))) return;
    void run(async () => {
      await open(key);
      setStatus(undefined);
    });
  };

  const doCreate = async () => {
    setError(undefined);
    setBusy(true);
    try {
      await create({ id, code: code.trim() || id.toUpperCase().slice(0, 12), nameEn: nameEn.trim(), nameAr: nameAr.trim() || undefined });
      setDialog(false);
      setNameEn('');
      setNameAr('');
      setCode('');
      setStatus(L(lang, 'Service created', 'تم إنشاء الخدمة'));
    } catch (e) {
      setError(e instanceof SaveError || e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className={s.root}>
      {online && (
        <Select
          className={s.select}
          aria-label={L(lang, 'Service', 'الخدمة')}
          value={stored ? definition.metadata.id : ''}
          onChange={(_, d) => d.value && doOpen(d.value)}
          disabled={busy}
        >
          {!stored && <option value="">{t(definition.metadata.name, lang)} ({L(lang, 'not saved', 'غير محفوظ')})</option>}
          {services.map((x) => (
            <option key={x.key} value={x.key}>
              {lang === 'ar' ? x.name.ar || x.name.en : x.name.en}
            </option>
          ))}
        </Select>
      )}
      <Button icon={<AddRegular />} onClick={() => setDialog(true)} disabled={!online || busy}>
        {L(lang, 'New service', 'خدمة جديدة')}
      </Button>
      <Button appearance={dirty ? 'primary' : 'secondary'} icon={<SaveRegular />} onClick={doSave} disabled={!online || busy}>
        {L(lang, 'Save', 'حفظ')}
      </Button>
      {busy ? <Spinner size="tiny" /> : status && <Text size={200} className={s.status}>{status}</Text>}

      <Dialog open={dialog} onOpenChange={(_, d) => setDialog(d.open)}>
        <DialogSurface>
          <DialogBody>
            <DialogTitle>{L(lang, 'New service', 'خدمة جديدة')}</DialogTitle>
            <DialogContent className={s.form}>
              <Text>
                {L(
                  lang,
                  'Starts with a portal "Submit request" step that goes straight to "Closed". Add steps, forms and teams in the tabs, then Save.',
                  'تبدأ بخطوة "تقديم الطلب" من البوابة تنتهي بـ "مغلق". أضف الخطوات والنماذج والفرق ثم احفظ.',
                )}
              </Text>
              <Field label={L(lang, 'Name (English)', 'الاسم (بالإنجليزية)')} required hint={nameEn ? `id: ${id}` : undefined}>
                <Input value={nameEn} onChange={(_, d) => setNameEn(d.value)} placeholder="Contact Us" />
              </Field>
              <Field label={L(lang, 'Name (Arabic)', 'الاسم (بالعربية)')}>
                <Input value={nameAr} onChange={(_, d) => setNameAr(d.value)} placeholder="اتصل بنا" dir="rtl" />
              </Field>
              <Field label={L(lang, 'Code', 'الرمز')}>
                <Input value={code} onChange={(_, d) => setCode(d.value)} placeholder="CONTACT" />
              </Field>
              {error && (
                <MessageBar intent="error">
                  <MessageBarBody>{error}</MessageBarBody>
                </MessageBar>
              )}
            </DialogContent>
            <DialogActions>
              <Button appearance="secondary" onClick={() => setDialog(false)}>
                {L(lang, 'Cancel', 'إلغاء')}
              </Button>
              <Button appearance="primary" onClick={doCreate} disabled={!nameEn.trim() || busy}>
                {L(lang, 'Create', 'إنشاء')}
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
    </div>
  );
}
