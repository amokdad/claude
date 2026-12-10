import type { Lang } from '@/shared/i18n';

/** Inline bilingual UI string for designer chrome (definition content uses LocalizedText). */
export const L = (en: string, ar: string, lang: Lang): string => (lang === 'ar' ? ar : en);
