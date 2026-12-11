import type { AiPage } from './aiApi';

type T = { en: string; ar: string };

export const S = {
  ask: { en: 'Ask AI', ar: 'اسأل الذكاء الاصطناعي' },
  title: { en: 'AI assistant', ar: 'المساعد الذكي' },
  intro: {
    en: 'Describe what you want to change. You will see a preview first; nothing changes until you apply it.',
    ar: 'صف ما تريد تغييره. سترى معاينة أولاً، ولن يتغير شيء حتى تطبقها.',
  },
  placeholder: { en: 'e.g. Add a manager approval after the review step', ar: 'مثال: أضف موافقة المدير بعد خطوة المراجعة' },
  send: { en: 'Send', ar: 'إرسال' },
  stop: { en: 'Stop', ar: 'إيقاف' },
  thinking: { en: 'Working on it…', ar: 'جارٍ العمل…' },
  apply: { en: 'Apply changes', ar: 'تطبيق التغييرات' },
  discard: { en: 'Discard', ar: 'تجاهل' },
  applied: { en: 'Applied. Review the result, then Save.', ar: 'تم التطبيق. راجع النتيجة ثم احفظ.' },
  discarded: { en: 'Discarded.', ar: 'تم التجاهل.' },
  stale: {
    en: 'The service changed after you asked. Ask again so the AI works on the latest version.',
    ar: 'تغيرت الخدمة بعد سؤالك. اسأل مرة أخرى ليعمل المساعد على أحدث نسخة.',
  },
  noChanges: { en: 'No changes proposed.', ar: 'لا توجد تغييرات مقترحة.' },
  cannotApply: {
    en: 'This proposal does not fit the service definition, so it cannot be applied. Try rephrasing.',
    ar: 'هذا الاقتراح لا يتوافق مع تعريف الخدمة ولا يمكن تطبيقه. حاول إعادة الصياغة.',
  },
  warnings: { en: 'Check before saving', ar: 'تحقق قبل الحفظ' },
  details: { en: 'Show the exact edits', ar: 'عرض التعديلات بالتفصيل' },
  added: { en: 'Added', ar: 'مضاف' },
  removed: { en: 'Removed', ar: 'محذوف' },
  changed: { en: 'Changed', ar: 'معدل' },
  you: { en: 'You', ar: 'أنت' },
  ai: { en: 'AI', ar: 'المساعد' },
  clear: { en: 'New conversation', ar: 'محادثة جديدة' },
  close: { en: 'Close', ar: 'إغلاق' },
  try: { en: 'Try', ar: 'جرّب' },
  notConfigured: {
    en: 'AI is not set up. Add your Azure OpenAI endpoint, deployment and key in Settings.',
    ar: 'المساعد الذكي غير مُعد. أضف عنوان Azure OpenAI والنموذج والمفتاح في الإعدادات.',
  },
} satisfies Record<string, T>;

export const PAGE_LABEL: Record<AiPage, T> = {
  journey: { en: 'Journey', ar: 'الرحلة' },
  forms: { en: 'Forms', ar: 'النماذج' },
  rules: { en: 'Rules & SLA', ar: 'القواعد ومستوى الخدمة' },
  org: { en: 'Org', ar: 'الهيكل التنظيمي' },
  data: { en: 'Data', ar: 'البيانات' },
  simulate: { en: 'Simulate', ar: 'المحاكاة' },
  versions: { en: 'Versions', ar: 'الإصدارات' },
  deploy: { en: 'Deploy', ar: 'النشر' },
  new: { en: 'New service', ar: 'خدمة جديدة' },
};

export const SUGGESTIONS: Partial<Record<AiPage, T[]>> = {
  journey: [
    { en: 'Add a manager approval step after the review', ar: 'أضف خطوة موافقة المدير بعد المراجعة' },
    { en: 'Add a rejection path that notifies the applicant', ar: 'أضف مسار رفض يُبلغ مقدم الطلب' },
  ],
  forms: [
    { en: 'Add an attachments section to the application form', ar: 'أضف قسم المرفقات إلى نموذج الطلب' },
    { en: 'Add email and mobile number fields, both required', ar: 'أضف حقلي البريد الإلكتروني ورقم الجوال كحقول إلزامية' },
  ],
  rules: [
    { en: 'Give every back-office step a 3 working day SLA', ar: 'اجعل مستوى الخدمة لكل خطوة في المكتب الخلفي 3 أيام عمل' },
    { en: 'Assign reviews round robin within the reviewers team', ar: 'وزّع المراجعات بالتناوب على فريق المراجعين' },
  ],
  org: [{ en: 'Add an Inspections team with a supervisor role', ar: 'أضف فريق التفتيش مع دور المشرف' }],
  data: [
    {
      en: 'Add a priority choice column (low, normal, high) to the case table',
      ar: 'أضف عمود اختيار للأولوية (منخفضة، عادية، عالية) إلى جدول الطلبات',
    },
  ],
};

export const tr = (text: T, lang: 'en' | 'ar') => (lang === 'ar' ? text.ar : text.en);
