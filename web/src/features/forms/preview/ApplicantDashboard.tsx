import { makeStyles, mergeClasses } from '@fluentui/react-components';
import type { ServiceDefinition, StatusCategory, Step } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import { formSteps } from '../model';
import { PP_TX } from './PowerPagesPreview';

export const DASH_TX = {
  en: {
    title: 'My requests',
    newRequest: 'New request',
    drafts: 'Drafts',
    draftHint: 'Drafts are kept for 30 days. Resume where you left off.',
    noDrafts: 'No drafts.',
    resume: 'Resume',
    discard: 'Discard',
    savedAgo: 'Saved',
    page: (i: number, n: number) => `page ${i} of ${n}`,
    submitted: 'Submitted requests',
    ref: 'Reference',
    service: 'Service',
    status: 'Status',
    updated: 'Last update',
    action: 'Action',
    resubmit: 'Update and resubmit',
    continue: 'Continue',
    view: 'View',
    actionNeeded: 'Action needed',
  },
  ar: {
    title: 'طلباتي',
    newRequest: 'طلب جديد',
    drafts: 'المسودات',
    draftHint: 'تُحفظ المسودات لمدة 30 يومًا. أكمل من حيث توقفت.',
    noDrafts: 'لا توجد مسودات.',
    resume: 'استكمال',
    discard: 'حذف',
    savedAgo: 'حُفظت',
    page: (i: number, n: number) => `الصفحة ${i} من ${n}`,
    submitted: 'الطلبات المقدمة',
    ref: 'الرقم المرجعي',
    service: 'الخدمة',
    status: 'الحالة',
    updated: 'آخر تحديث',
    action: 'الإجراء',
    resubmit: 'تحديث وإعادة الإرسال',
    continue: 'متابعة',
    view: 'عرض',
    actionNeeded: 'مطلوب إجراء',
  },
};

const BADGE: Record<StatusCategory, { bg: string; fg: string }> = {
  open: { bg: '#e8f1fb', fg: '#0f548c' },
  pending: { bg: '#fff4ce', fg: '#8a5300' },
  closedSuccess: { bg: '#dff6dd', fg: '#0e700e' },
  closedFailure: { bg: '#fde7e9', fg: '#a4262c' },
  cancelled: { bg: '#f3f2f1', fg: '#605e5c' },
};

const useStyles = makeStyles({
  frame: { background: '#fff', color: '#222', borderRadius: '8px', overflow: 'hidden', border: '1px solid #ddd', fontFamily: "'Segoe UI', 'Noto Sans Arabic', sans-serif", fontSize: '14px' },
  top: { display: 'flex', alignItems: 'center', gap: '10px', padding: '10px 16px', background: '#0b3d5c', color: '#fff' },
  logo: { width: '22px', height: '22px', borderRadius: '50%', background: '#d4a017' },
  spacer: { flex: 1 },
  body: { padding: '16px 20px', display: 'flex', flexDirection: 'column', gap: '16px' },
  head: { display: 'flex', alignItems: 'center', gap: '12px' },
  h2: { margin: 0, fontSize: '22px', fontWeight: 600 },
  h3: { margin: '0 0 6px', fontSize: '16px', fontWeight: 600 },
  muted: { color: '#666', fontSize: '12px' },
  draft: { display: 'flex', alignItems: 'center', gap: '12px', border: '1px solid #e0e0e0', borderRadius: '6px', padding: '10px 12px' },
  bar: { width: '80px', height: '6px', background: '#e0e0e0', borderRadius: '3px', overflow: 'hidden' },
  fill: { height: '100%', background: '#0b3d5c' },
  table: { width: '100%', borderCollapse: 'collapse', '& th, & td': { padding: '8px', borderBottom: '1px solid #eee', textAlign: 'start' }, '& th': { fontSize: '12px', color: '#666', fontWeight: 600 } },
  badge: { padding: '2px 8px', borderRadius: '10px', fontSize: '12px', whiteSpace: 'nowrap' },
  btn: { padding: '4px 12px', borderRadius: '4px', border: '1px solid #0b3d5c', background: '#fff', color: '#0b3d5c', cursor: 'pointer', fontSize: '13px' },
  primary: { background: '#0b3d5c', color: '#fff' },
  flag: { color: '#8a5300', fontSize: '12px', fontWeight: 600 },
});

export interface Draft {
  formId: string;
  stepId: string;
  page: number;
  pages: number;
  savedAt: Date;
}

export interface ApplicantDashboardProps {
  definition: ServiceDefinition;
  lang: Lang;
  drafts: Draft[];
  /** Opens a portal step's form in the Power Pages preview (resume a draft, resubmit, continue). */
  onOpenStep: (stepId: string, page?: number) => void;
  onDiscardDraft: (formId: string) => void;
}

interface Row {
  ref: string;
  statusId: string;
  daysAgo: number;
  step?: Step;
}

/**
 * Applicant dashboard on the portal: drafts with save-and-resume, submitted requests with
 * their applicant-visible status, and a resubmission action where the journey hands work
 * back to the applicant (a portal step that sets that status).
 */
export function ApplicantDashboard({ definition, lang, drafts, onOpenStep, onDiscardDraft }: ApplicantDashboardProps) {
  const s = useStyles();
  const L = DASH_TX[lang];
  const P = PP_TX[lang];
  const statuses = (definition.journey.statusModel ?? []).filter((x) => x.visibleToApplicant !== false);
  const portalSteps = formSteps(definition).filter((x) => x.channel === 'portal');
  const start = portalSteps.find((x) => x.type === 'start') ?? portalSteps[0];
  const code = definition.metadata.code ?? 'REQ';
  const year = new Date().getFullYear();

  // Sample requests: the statuses that hand work back to the applicant first, then a few others.
  const actionable = statuses.filter((st) => portalSteps.some((p) => p.status === st.id && p.type !== 'start'));
  const others = statuses.filter((st) => !actionable.includes(st)).slice(-3);
  const rows: Row[] = [...actionable, ...others].slice(0, 5).map((st, i) => ({
    ref: `${code}-${year}-${String(417 - i * 29).padStart(5, '0')}`,
    statusId: st.id,
    daysAgo: i * 6 + 1,
    step: portalSteps.find((p) => p.status === st.id && p.type !== 'start'),
  }));

  const fmt = (d: Date) => new Intl.DateTimeFormat(lang === 'ar' ? 'ar-AE' : 'en-GB', { day: 'numeric', month: 'short', year: 'numeric' }).format(d);
  const daysAgo = (n: number) => new Date(Date.now() - n * 86_400_000);

  return (
    <div className={s.frame} data-testid="applicant-dashboard">
      <div className={s.top}>
        <span className={s.logo} />
        <b>{P.portal}</b>
        <span className={s.spacer} />
        <span>{P.requests}</span>
        <span>{P.account}</span>
      </div>
      <div className={s.body}>
        <div className={s.head}>
          <h2 className={s.h2}>{L.title}</h2>
          <span className={s.spacer} />
          {start && (
            <button type="button" className={mergeClasses(s.btn, s.primary)} onClick={() => onOpenStep(start.id, 0)}>
              + {L.newRequest}
            </button>
          )}
        </div>

        <section aria-label={L.drafts}>
          <h3 className={s.h3}>{L.drafts}</h3>
          <div className={s.muted}>{L.draftHint}</div>
          {drafts.length === 0 && <div className={s.muted}>{L.noDrafts}</div>}
          {drafts.map((d) => {
            const step = definition.journey.steps.find((x) => x.id === d.stepId);
            return (
              <div key={d.formId} className={s.draft} style={{ marginTop: '8px' }}>
                <div style={{ flex: 1 }}>
                  <b>{t(definition.metadata.name, lang)}</b>
                  <div className={s.muted}>
                    {t(step?.name, lang)} · {L.page(d.page + 1, d.pages)} · {L.savedAgo} {fmt(d.savedAt)}
                  </div>
                </div>
                <div className={s.bar} aria-hidden>
                  <div className={s.fill} style={{ width: `${Math.round(((d.page + 1) / Math.max(1, d.pages)) * 100)}%` }} />
                </div>
                <button type="button" className={mergeClasses(s.btn, s.primary)} onClick={() => onOpenStep(d.stepId, d.page)}>
                  {L.resume}
                </button>
                <button type="button" className={s.btn} onClick={() => onDiscardDraft(d.formId)}>
                  {L.discard}
                </button>
              </div>
            );
          })}
        </section>

        <section aria-label={L.submitted}>
          <h3 className={s.h3}>{L.submitted}</h3>
          <table className={s.table}>
            <thead>
              <tr>
                <th>{L.ref}</th>
                <th>{L.service}</th>
                <th>{L.status}</th>
                <th>{L.updated}</th>
                <th>{L.action}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => {
                const st = statuses.find((x) => x.id === r.statusId)!;
                const c = BADGE[st.category ?? 'open'];
                return (
                  <tr key={r.ref}>
                    <td>
                      <bdi dir="ltr" style={{ whiteSpace: 'nowrap' }}>
                        {r.ref}
                      </bdi>
                    </td>
                    <td>{t(definition.metadata.name, lang)}</td>
                    <td>
                      <span className={s.badge} style={{ background: c.bg, color: c.fg }}>
                        {t(st.label, lang)}
                      </span>
                      {r.step && <div className={s.flag}>● {L.actionNeeded}</div>}
                    </td>
                    <td>{fmt(daysAgo(r.daysAgo))}</td>
                    <td>
                      {r.step ? (
                        <button type="button" className={mergeClasses(s.btn, s.primary)} onClick={() => onOpenStep(r.step!.id, 0)}>
                          {st.category === 'pending' && r.step.type === 'task' ? L.resubmit : L.continue}
                        </button>
                      ) : (
                        <button type="button" className={s.btn}>
                          {L.view}
                        </button>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </section>
      </div>
    </div>
  );
}
