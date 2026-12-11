import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router';
import {
  Badge,
  Button,
  Dialog,
  Textarea,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Field,
  Input,
  makeStyles,
  mergeClasses,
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
import { useAi } from '@/features/ai/AiContext';

const useStyles = makeStyles({
  root: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, flex: 1, minWidth: 0 },
  switcher: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, minWidth: 0 },
  select: { minWidth: '220px', maxWidth: '320px', '& select': { fontWeight: tokens.fontWeightSemibold } },
  name: { whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' },
  meta: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalXS, flexShrink: 0, '@media (max-width: 900px)': { display: 'none' } },
  spacer: { flex: 1 },
  source: {
    display: 'inline-flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalXS,
    color: tokens.colorNeutralForeground3,
    whiteSpace: 'nowrap',
    '@media (max-width: 1200px)': { display: 'none' },
  },
  dot: { width: '8px', height: '8px', borderRadius: tokens.borderRadiusCircular, flexShrink: 0 },
  online: { background: tokens.colorPaletteGreenBackground3 },
  offline: { background: tokens.colorNeutralForeground4 },
  actions: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, flexShrink: 0 },
  form: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalM },
  status: { color: tokens.colorNeutralForeground3, whiteSpace: 'nowrap', '@media (max-width: 1300px)': { display: 'none' } },
});

const L = (lang: 'en' | 'ar', en: string, ar: string) => (lang === 'ar' ? ar : en);

/** Header controls: pick the service being designed, create a new one, save the open version. */
export function ServiceBar({ onError }: { onError: (message: string | undefined) => void }) {
  const s = useStyles();
  const { definition, services, source, dirty, lang, open, create, save } = useDefinition();
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState<string>();
  const [dialog, setDialog] = useState(false);
  const navigate = useNavigate();
  const [nameEn, setNameEn] = useState('');
  const [nameAr, setNameAr] = useState('');
  const [code, setCode] = useState('');
  const [description, setDescription] = useState('');
  const ai = useAi();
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
      navigate('/guide');
      if (ai.enabled && description.trim()) {
        // Draft the whole service with AI: the panel shows a preview to apply or discard.
        const name = nameAr.trim() ? `${nameEn.trim()} / ${nameAr.trim()}` : nameEn.trim();
        ai.openPanel({ page: 'new', prompt: `Service: ${name}\n\n${description.trim()}`, autoSendFor: id });
        setDescription('');
      }
    } catch (e) {
      setError(e instanceof SaveError || e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className={s.root}>
      <div className={s.switcher}>
      {online ? (
        <Select
          appearance="filled-darker"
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
      ) : (
        <Text weight="semibold" size={400} className={s.name}>
          {t(definition.metadata.name, lang)}
        </Text>
      )}
        <span className={s.meta}>
          <Badge appearance="tint" shape="rounded">v{definition.versioning.version}</Badge>
          <Badge appearance="outline" shape="rounded" color={definition.versioning.status === 'published' ? 'success' : 'informative'}>
            {definition.versioning.status}
          </Badge>
          {dirty && (
            <Badge appearance="tint" shape="rounded" color="warning">
              {L(lang, 'unsaved', 'غير محفوظ')}
            </Badge>
          )}
        </span>
      </div>
      <span className={s.spacer} />
      {busy ? <Spinner size="tiny" /> : status && <Text size={200} className={s.status}>{status}</Text>}
      <Text size={200} className={s.source} title={online ? undefined : L(lang, 'API not reachable: showing the bundled sample', 'الواجهة غير متاحة: يتم عرض النموذج المضمن')}>
        <span className={mergeClasses(s.dot, online ? s.online : s.offline)} />
        {online ? 'API' : L(lang, 'offline sample', 'نموذج دون اتصال')}
      </Text>
      <div className={s.actions}>
        <Button appearance="subtle" icon={<AddRegular />} onClick={() => setDialog(true)} disabled={!online || busy}>
          {L(lang, 'New service', 'خدمة جديدة')}
        </Button>
        <Button appearance={dirty ? 'primary' : 'secondary'} icon={<SaveRegular />} onClick={doSave} disabled={!online || busy}>
          {L(lang, 'Save', 'حفظ')}
        </Button>
      </div>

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
              {ai.enabled && (
                <Field
                  label={L(lang, 'Describe the service (optional, AI drafts it)', 'صف الخدمة (اختياري، يصممها المساعد الذكي)')}
                  hint={L(
                    lang,
                    'Who applies, what they submit, who reviews and approves, fees and time limits. You will preview the draft before applying it.',
                    'من يتقدم، وما يقدمه، ومن يراجع ويوافق، والرسوم والمدد. ستعاين المسودة قبل تطبيقها.',
                  )}
                >
                  <Textarea
                    value={description}
                    onChange={(_, d) => setDescription(d.value)}
                    rows={4}
                    resize="vertical"
                    placeholder={L(
                      lang,
                      'Citizens request a building permit on the portal and upload plans. An engineer reviews within 5 working days, a site inspection is optional, the manager approves, then the applicant pays a 500 AED fee.',
                      'يتقدم المواطنون بطلب رخصة بناء عبر البوابة ويرفعون المخططات. يراجع مهندس الطلب خلال 5 أيام عمل، والتفتيش الميداني اختياري، ويوافق المدير، ثم يدفع مقدم الطلب رسوماً قدرها 500 درهم.',
                    )}
                  />
                </Field>
              )}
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
