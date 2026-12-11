import { Checkbox, Field, Input, makeStyles, Text, Textarea, tokens } from '@fluentui/react-components';
import type { Audience, EntryChannel, LocalizedText, ServiceMetadata } from '@/generated/serviceDefinition';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';

const useStyles = makeStyles({
  card: {
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalL,
    padding: tokens.spacingHorizontalXL,
    background: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusXLarge,
    boxShadow: tokens.shadow2,
    maxWidth: '960px',
  },
  row: { display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(260px, 1fr))', gap: tokens.spacingHorizontalL },
  checks: { display: 'flex', flexWrap: 'wrap', gap: tokens.spacingHorizontalM },
  h2: { margin: 0 },
});

const CHANNELS: { id: EntryChannel; en: string; ar: string }[] = [
  { id: 'portal', en: 'Portal (Power Pages)', ar: 'البوابة (Power Pages)' },
  { id: 'backoffice', en: 'Back office (Dynamics 365)', ar: 'المكتب الخلفي (Dynamics 365)' },
  { id: 'counter', en: 'Service counter', ar: 'مركز الخدمة' },
  { id: 'mobile', en: 'Mobile app', ar: 'تطبيق الجوال' },
  { id: 'email', en: 'Email', ar: 'البريد الإلكتروني' },
  { id: 'api', en: 'API', ar: 'واجهة برمجية' },
];

const AUDIENCES: { id: Audience; en: string; ar: string }[] = [
  { id: 'individual', en: 'Individuals', ar: 'الأفراد' },
  { id: 'business', en: 'Businesses', ar: 'الشركات' },
  { id: 'government', en: 'Government entities', ar: 'الجهات الحكومية' },
  { id: 'internal', en: 'Internal staff', ar: 'الموظفون' },
];

/** Wizard step 1: the service's identity. Edits metadata only. */
export function BasicsPage() {
  const s = useStyles();
  const { definition, update, lang } = useDefinition();
  const m = definition.metadata;
  const ar = lang === 'ar';
  const L = (en: string, arText: string) => (ar ? arText : en);
  const set = (patch: Partial<ServiceMetadata>) => update((d) => ({ ...d, metadata: { ...d.metadata, ...patch } }));
  const text = (key: 'name' | 'description', l: keyof LocalizedText, value: string) =>
    set({ [key]: { ...{ en: '', ...m[key] }, [l]: value } } as Partial<ServiceMetadata>);
  const toggle = <V extends string>(list: V[] | undefined, v: V, on: boolean) => {
    const cur = list ?? [];
    return on ? [...cur.filter((x) => x !== v), v] : cur.filter((x) => x !== v);
  };

  return (
    <>
      <PageHeader title={L('Basics', 'المعلومات الأساسية')} subtitle={L('Who the service is for and how people reach it. Shown in the service catalog and on the portal.', 'لمن الخدمة وكيف يصل إليها الناس. يظهر في دليل الخدمات وعلى البوابة.')} />
      <div className={s.card}>
        <Text as="h2" size={400} weight="semibold" className={s.h2}>
          {L('Identity', 'الهوية')}
        </Text>
        <div className={s.row}>
          <Field label={L('Name (English)', 'الاسم (بالإنجليزية)')} required>
            <Input dir="ltr" value={m.name.en} onChange={(_, v) => text('name', 'en', v.value)} />
          </Field>
          <Field label={L('Name (Arabic)', 'الاسم (بالعربية)')} required>
            <Input dir="rtl" value={m.name.ar ?? ''} onChange={(_, v) => text('name', 'ar', v.value)} />
          </Field>
        </div>
        <div className={s.row}>
          <Field label={L('Business code', 'رمز الخدمة')} required hint={L('e.g. TL-REN', 'مثال: TL-REN')}>
            <Input dir="ltr" value={m.code} onChange={(_, v) => set({ code: v.value })} />
          </Field>
          <Field label={L('Category', 'التصنيف')}>
            <Input value={m.category ?? ''} onChange={(_, v) => set({ category: v.value || undefined })} />
          </Field>
          <Field label={L('Case number format', 'صيغة رقم الطلب')} hint="REN-{yyyy}-{seq:6}">
            <Input dir="ltr" value={m.caseNumberFormat ?? ''} onChange={(_, v) => set({ caseNumberFormat: v.value || undefined })} />
          </Field>
        </div>
        <div className={s.row}>
          <Field label={L('Description (English)', 'الوصف (بالإنجليزية)')}>
            <Textarea dir="ltr" resize="vertical" value={m.description?.en ?? ''} onChange={(_, v) => text('description', 'en', v.value)} />
          </Field>
          <Field label={L('Description (Arabic)', 'الوصف (بالعربية)')}>
            <Textarea dir="rtl" resize="vertical" value={m.description?.ar ?? ''} onChange={(_, v) => text('description', 'ar', v.value)} />
          </Field>
        </div>
      </div>
      <div className={s.card}>
        <Text as="h2" size={400} weight="semibold" className={s.h2}>
          {L('Reach', 'الوصول')}
        </Text>
        <Field label={L('Entry channels', 'قنوات التقديم')} hint={L('Where a case can be started. Pick at least one.', 'من أين يمكن بدء الطلب. اختر قناة واحدة على الأقل.')}>
          <div className={s.checks}>
            {CHANNELS.map((c) => (
              <Checkbox
                key={c.id}
                label={ar ? c.ar : c.en}
                checked={m.entryChannels.includes(c.id)}
                onChange={(_, v) => {
                  const next = toggle(m.entryChannels, c.id, !!v.checked);
                  if (next.length) set({ entryChannels: next as ServiceMetadata['entryChannels'] });
                }}
              />
            ))}
          </div>
        </Field>
        <Field label={L('Audience', 'الفئة المستهدفة')}>
          <div className={s.checks}>
            {AUDIENCES.map((a) => (
              <Checkbox
                key={a.id}
                label={ar ? a.ar : a.en}
                checked={m.audience?.includes(a.id) ?? false}
                onChange={(_, v) => set({ audience: toggle(m.audience, a.id, !!v.checked) })}
              />
            ))}
          </div>
        </Field>
      </div>
    </>
  );
}
