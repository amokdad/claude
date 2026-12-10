import type { InFlightPolicy } from '@/generated/serviceDefinition';
import type { DefinitionChange, VersionStatus } from './versionsApi';

type L = { en: string; ar: string };

export const STATUS_LABEL: Record<VersionStatus, L> = {
  Draft: { en: 'Draft', ar: 'مسودة' },
  InReview: { en: 'In review', ar: 'قيد المراجعة' },
  Approved: { en: 'Approved', ar: 'معتمد' },
  Published: { en: 'Published', ar: 'منشور' },
  Retired: { en: 'Retired', ar: 'متقاعد' },
};

/** Button label for moving a version to a status. */
export const ACTION_LABEL: Record<VersionStatus, L> = {
  Draft: { en: 'Back to draft', ar: 'إعادة إلى مسودة' },
  InReview: { en: 'Submit for review', ar: 'إرسال للمراجعة' },
  Approved: { en: 'Approve', ar: 'اعتماد' },
  Published: { en: 'Publish', ar: 'نشر' },
  Retired: { en: 'Retire', ar: 'إيقاف' },
};

export const STATUS_COLOR: Record<VersionStatus, 'informative' | 'warning' | 'success' | 'brand' | 'subtle'> = {
  Draft: 'informative',
  InReview: 'warning',
  Approved: 'brand',
  Published: 'success',
  Retired: 'subtle',
};

export const IN_FLIGHT: Record<InFlightPolicy, { title: L; body: L }> = {
  finishOnOriginal: {
    title: { en: 'Finish on their own version', ar: 'الإكمال على إصدارها' },
    body: {
      en: 'In-flight cases stay on the version they started on until they close. New cases use the newest deployed version.',
      ar: 'تبقى الطلبات الجارية على الإصدار الذي بدأت به حتى إغلاقها، وتستخدم الطلبات الجديدة أحدث إصدار منشور.',
    },
  },
  migrateAtNextStep: {
    title: { en: 'Move at the next step boundary', ar: 'الانتقال عند الخطوة التالية' },
    body: {
      en: 'Cases move to the new version when they leave their current step. Removed steps need a step mapping.',
      ar: 'تنتقل الطلبات إلى الإصدار الجديد عند مغادرة خطوتها الحالية، وتحتاج الخطوات المحذوفة إلى ربط.',
    },
  },
  migrateImmediately: {
    title: { en: 'Move immediately', ar: 'الانتقال فوراً' },
    body: {
      en: 'Cases move to the new version on deploy. Removed steps need a step mapping.',
      ar: 'تنتقل الطلبات إلى الإصدار الجديد عند النشر، وتحتاج الخطوات المحذوفة إلى ربط.',
    },
  },
};

const SYMBOL = { Added: '+', Removed: '−', Changed: '~' } as const;

/** One readable line per change, e.g. "+ step Site inspection" or "~ field renewalApplication.period (label)". */
export function describeChange(c: DefinitionChange): string {
  const name = c.label && c.label !== c.id ? `${c.label} (${c.id})` : c.id;
  const props = c.change === 'Changed' && c.properties.length ? ` · ${c.properties.join(', ')}` : '';
  return `${SYMBOL[c.change]} ${c.area} ${name}${props}`;
}

/** Groups changes by area, keeping a stable area order. */
export function groupChanges(changes: DefinitionChange[]): [string, DefinitionChange[]][] {
  const map = new Map<string, DefinitionChange[]>();
  for (const c of changes) map.set(c.area, [...(map.get(c.area) ?? []), c]);
  return [...map.entries()];
}

/** Semver-ish compare for sorting newest first. */
export function compareVersions(a: string, b: string): number {
  const pa = a.split(/[-+]/)[0].split('.').map((x) => Number(x) || 0);
  const pb = b.split(/[-+]/)[0].split('.').map((x) => Number(x) || 0);
  for (let i = 0; i < Math.max(pa.length, pb.length); i++) {
    const d = (pa[i] ?? 0) - (pb[i] ?? 0);
    if (d !== 0) return d;
  }
  return 0;
}
