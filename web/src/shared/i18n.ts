import type { LocalizedText } from '@/generated/serviceDefinition';

export type Lang = 'en' | 'ar';

/** Picks the label for the current language, falling back to English. */
export function t(text: LocalizedText | undefined, lang: Lang): string {
  if (!text) return '';
  return (lang === 'ar' ? text.ar : undefined) || text.en;
}

export const dirFor = (lang: Lang): 'ltr' | 'rtl' => (lang === 'ar' ? 'rtl' : 'ltr');
