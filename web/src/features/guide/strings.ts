import type { Lang } from '@/shared/i18n';

type T = { en: string; ar: string };

export const tr = (x: T, lang: Lang) => (lang === 'ar' ? x.ar : x.en);

export const G = {
  overview: { en: 'Overview', ar: 'نظرة عامة' },
  setup: { en: 'Service setup', ar: 'إعداد الخدمة' },
  guided: { en: 'Guided', ar: 'موجّه' },
  guidedHint: { en: 'Guided mode walks you through each step. Turn it off to see the plain page list.', ar: 'الوضع الموجّه يرشدك خطوة بخطوة. أوقفه لعرض قائمة الصفحات فقط.' },
  done: { en: 'Done', ar: 'مكتمل' },
  required: { en: 'Required', ar: 'مطلوب' },
  recommended: { en: 'Recommended', ar: 'موصى به' },
  optional: { en: 'Recommended', ar: 'موصى به' },
  fix: { en: 'Fix', ar: 'إصلاح' },
  open: { en: 'Open', ar: 'فتح' },
  askAiItem: { en: 'Do this with AI', ar: 'نفّذ ذلك بالمساعد الذكي' },
  askAi: { en: 'Help with this step', ar: 'ساعدني في هذه الخطوة' },
  checklist: { en: 'Checklist', ar: 'قائمة التحقق' },
  back: { en: 'Back', ar: 'السابق' },
  next: { en: 'Next', ar: 'التالي' },
  finish: { en: 'Back to overview', ar: 'العودة إلى النظرة العامة' },
  allDone: { en: 'Everything required here is done.', ar: 'اكتمل كل المطلوب هنا.' },
  nextTodo: { en: 'Next to do:', ar: 'التالي:' },
  continue: { en: 'Continue', ar: 'متابعة' },
  start: { en: 'Start', ar: 'ابدأ' },
  review: { en: 'Review', ar: 'مراجعة' },
  ready: { en: 'Ready to publish and deploy', ar: 'جاهزة للإصدار والنشر' },
  stateDone: { en: 'Complete', ar: 'مكتمل' },
  stateProgress: { en: 'In progress', ar: 'قيد العمل' },
  stateTodo: { en: 'Not started', ar: 'لم يبدأ' },
  overviewSub: {
    en: 'Follow the steps in order, or open any step from the sidebar. Each step shows what is still missing and takes you to where you fix it.',
    ar: 'اتبع الخطوات بالترتيب أو افتح أي خطوة من القائمة الجانبية. تعرض كل خطوة ما ينقصها وتنقلك إلى مكان إصلاحه.',
  },
} satisfies Record<string, T>;

export const stepOf = (i: number, n: number, lang: Lang) => (lang === 'ar' ? `الخطوة ${i} من ${n}` : `Step ${i} of ${n}`);
export const leftText = (required: number, lang: Lang) =>
  lang === 'ar' ? `${required} مطلوب متبقٍ` : `${required} required left`;
export const countText = (done: number, total: number, lang: Lang) => (lang === 'ar' ? `${done} من ${total}` : `${done} of ${total}`);
