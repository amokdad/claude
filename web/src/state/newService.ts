import type { ServiceDefinition } from '@/generated/serviceDefinition';

/** "Contact us form" -> "contactUsForm". Falls back to "newService". */
export function toServiceId(name: string): string {
  const words = name
    .normalize('NFKD')
    .replace(/[^A-Za-z0-9 ]+/g, ' ')
    .trim()
    .split(/\s+/)
    .filter(Boolean);
  if (!words.length) return 'newService';
  const id = words.map((w, i) => (i === 0 ? w.toLowerCase() : w[0].toUpperCase() + w.slice(1).toLowerCase())).join('');
  return /^[A-Za-z]/.test(id) ? id : `s${id}`;
}

export interface NewServiceInput {
  id: string;
  code: string;
  nameEn: string;
  nameAr?: string;
}

/**
 * Smallest valid service: a portal "Submit" start step that ends in "Closed".
 * Everything else (steps, forms, teams, rules) is added in the designer tabs.
 */
export function blankService({ id, code, nameEn, nameAr }: NewServiceInput): ServiceDefinition {
  return {
    schemaVersion: '1.0',
    metadata: {
      id,
      code,
      name: { en: nameEn, ar: nameAr || nameEn },
      entryChannels: ['portal'],
      languages: ['en', 'ar'],
      defaultLanguage: 'en',
    },
    versioning: { version: '1.0.0', status: 'draft' },
    journey: {
      startStepId: 'submit',
      lanes: [
        { channel: 'portal', label: { en: 'Applicant (portal)', ar: 'مقدم الطلب (البوابة)' } },
        { channel: 'backoffice', label: { en: 'Back office', ar: 'المكتب الخلفي' } },
        { channel: 'system', label: { en: 'System', ar: 'النظام' } },
      ],
      steps: [
        {
          id: 'submit',
          type: 'start',
          name: { en: 'Submit request', ar: 'تقديم الطلب' },
          channel: 'portal',
          outcomes: [{ id: 'submitted', label: { en: 'Submit', ar: 'تقديم' }, style: 'positive' }],
          position: { x: 40, y: 60 },
        },
        {
          id: 'closed',
          type: 'end',
          name: { en: 'Closed', ar: 'مغلق' },
          channel: 'system',
          end: { result: 'success' },
          position: { x: 400, y: 380 },
        },
      ],
      transitions: [{ id: 't_submit_closed', from: 'submit', to: 'closed', outcomeId: 'submitted' }],
    },
    forms: [],
  };
}
