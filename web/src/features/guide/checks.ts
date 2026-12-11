import type { ServiceDefinition, Step } from '@/generated/serviceDefinition';
import { validateJourney } from '@/features/journey/validate';

/**
 * Completeness checks for the guided wizard. Every check is a pure function of the definition
 * (plus a few "I did this" acknowledgements kept in the browser for steps the document cannot
 * prove, such as running a simulation). The API's validator stays the authority before publish;
 * these checks only tell the designer what is still missing and where to fix it.
 */

export type T = { en: string; ar: string };

export interface CheckItem {
  id: string;
  label: T;
  done: boolean;
  /** Required items block "complete"; the rest are recommendations. */
  required: boolean;
  /** Where to fix it. Defaults to the step's own page. */
  to?: string;
  /** Count shown next to the label, e.g. "3 steps". */
  detail?: T;
  /** Acknowledgement key: the item is ticked by the designer, not computed. */
  ack?: string;
}

const HUMAN: Step['type'][] = ['task', 'approval'];
const humanSteps = (d: ServiceDefinition) => d.journey.steps.filter((s) => HUMAN.includes(s.type));
const has = (v: unknown) => (typeof v === 'string' ? v.trim().length > 0 : v !== undefined && v !== null);
const both = (x?: { en?: string; ar?: string }) => has(x?.en) && has(x?.ar);
const usesPortal = (d: ServiceDefinition) =>
  d.metadata.entryChannels.includes('portal') || d.journey.steps.some((s) => s.channel === 'portal');
const usesBackOffice = (d: ServiceDefinition) =>
  d.metadata.entryChannels.includes('backoffice') || d.journey.steps.some((s) => s.channel === 'backoffice');

const n = (count: number, en: string, ar: string): T => ({ en: `${count} ${en}`, ar: `${count} ${ar}` });
const missing = (count: number): T | undefined => (count > 0 ? n(count, 'missing', 'ناقصة') : undefined);

function item(id: string, label: T, done: boolean, required: boolean, extra: Partial<CheckItem> = {}): CheckItem {
  return { id, label, done, required, ...extra };
}

export function basicsChecks(d: ServiceDefinition): CheckItem[] {
  const m = d.metadata;
  return [
    item('name', { en: 'Name the service in English and Arabic', ar: 'سمِّ الخدمة بالعربية والإنجليزية' }, both(m.name), true),
    item('code', { en: 'Give it a business code', ar: 'حدد رمز الخدمة' }, has(m.code), true),
    item('channels', { en: 'Choose how applicants reach it (entry channels)', ar: 'اختر قنوات تقديم الطلب' }, m.entryChannels.length > 0, true),
    item('description', { en: 'Describe what the service does', ar: 'صف ما تقدمه الخدمة' }, both(m.description), false),
    item('audience', { en: 'Say who it is for (audience)', ar: 'حدد الفئة المستهدفة' }, (m.audience?.length ?? 0) > 0, false),
    item('caseNumber', { en: 'Set the case number format', ar: 'حدد صيغة رقم الطلب' }, has(m.caseNumberFormat), false),
    item('category', { en: 'Pick a category for the catalog', ar: 'اختر تصنيفاً للخدمة' }, has(m.category), false),
  ];
}

export function statusChecks(d: ServiceDefinition): CheckItem[] {
  const statuses = d.journey.statusModel ?? [];
  const ids = new Set(statuses.map((s) => s.id));
  const needStatus = d.journey.steps.filter((s) => [...HUMAN, 'payment', 'end'].includes(s.type));
  const unmapped = needStatus.filter((s) => !s.status || !ids.has(s.status)).length;
  return [
    item('any', { en: 'Add the case statuses', ar: 'أضف حالات الطلب' }, statuses.length > 0, true),
    item(
      'closed',
      { en: 'Include a successful and an unsuccessful closing status', ar: 'أضف حالة إغلاق ناجحة وأخرى غير ناجحة' },
      statuses.some((s) => s.category === 'closedSuccess') && statuses.some((s) => s.category === 'closedFailure' || s.category === 'cancelled'),
      false,
    ),
    item(
      'steps',
      { en: 'Set the status each human, payment and end step shows', ar: 'حدد الحالة لكل خطوة بشرية أو دفع أو نهاية' },
      statuses.length > 0 && unmapped === 0,
      false,
      { detail: missing(unmapped), to: '/journey?panel=statuses' },
    ),
    item(
      'applicant',
      { en: 'Mark which statuses the applicant sees', ar: 'حدد الحالات التي يراها مقدم الطلب' },
      statuses.some((s) => s.visibleToApplicant),
      false,
    ),
    item('labels', { en: 'Label every status in English and Arabic', ar: 'سمِّ كل حالة بالعربية والإنجليزية' }, statuses.length > 0 && statuses.every((s) => both(s.label)), false),
  ];
}

export function orgChecks(d: ServiceDefinition): CheckItem[] {
  const roles = d.org?.roles ?? [];
  const roleIds = new Set(roles.map((r) => r.id));
  const noActor = humanSteps(d).filter((s) => !s.actorRoleId || !roleIds.has(s.actorRoleId)).length;
  const internal = roles.filter((r) => r.audience !== 'external' && r.id !== 'system');
  const unmappedInternal = internal.filter((r) => !r.dataverseSecurityRoles?.length).length;
  const external = roles.filter((r) => r.audience === 'external');
  const checks = [
    item('roles', { en: 'Add the roles that work on the service', ar: 'أضف الأدوار التي تعمل على الخدمة' }, roles.length > 0, true),
    item('actors', { en: 'Give every human step a role', ar: 'حدد دوراً لكل خطوة بشرية' }, humanSteps(d).length > 0 && noActor === 0, true, {
      detail: missing(noActor),
      to: '/journey',
    }),
    item(
      'security',
      { en: 'Map back-office roles to Dynamics security roles', ar: 'اربط أدوار المكتب الخلفي بأدوار الأمان في Dynamics' },
      internal.length > 0 && unmappedInternal === 0,
      false,
      { detail: missing(unmappedInternal) },
    ),
    item('teams', { en: 'Create the teams (queues) that receive work', ar: 'أنشئ الفرق (الطوابير) التي تستلم العمل' }, (d.org?.teams?.length ?? 0) > 0, false),
  ];
  if (usesPortal(d))
    checks.splice(
      2,
      0,
      item('external', { en: 'Add an applicant (external) role for the portal', ar: 'أضف دور مقدم الطلب (خارجي) للبوابة' }, external.length > 0, true),
    );
  return checks;
}

export function dataChecks(d: ServiceDefinition): CheckItem[] {
  const tables = d.data?.tables ?? [];
  const caseTable = tables.find((t) => t.isCaseTable);
  const statuses = d.journey.statusModel ?? [];
  const mapped = new Set((d.data?.statusMappings ?? []).map((m) => m.statusId));
  const unmappedStatuses = statuses.filter((s) => !mapped.has(s.id)).length;
  return [
    item('solution', { en: 'Set the solution name and publisher prefix', ar: 'حدد اسم الحل وبادئة الناشر' }, has(d.data?.solutionName) && has(d.data?.publisherPrefix), true),
    item('caseTable', { en: 'Choose the table that holds each case', ar: 'اختر الجدول الذي يحفظ كل طلب' }, !!caseTable, true),
    item(
      'statusMap',
      { en: 'Map case statuses to Dataverse status reasons', ar: 'اربط حالات الطلب بأسباب الحالة في Dataverse' },
      statuses.length > 0 && unmappedStatuses === 0,
      false,
      { detail: missing(unmappedStatuses) },
    ),
    item('choices', { en: 'Define shared choice sets (optional)', ar: 'عرّف مجموعات الخيارات المشتركة (اختياري)' }, (d.data?.choices?.length ?? 0) > 0, false),
    item('variables', { en: 'Add case variables for rules (optional)', ar: 'أضف متغيرات الطلب للقواعد (اختياري)' }, (d.variables?.length ?? 0) > 0, false, {
      to: '/rules?view=variables',
    }),
  ];
}

export function formChecks(d: ServiceDefinition): CheckItem[] {
  const forms = d.forms ?? [];
  const byId = new Map(forms.map((f) => [f.id, f]));
  const start = d.journey.steps.find((s) => s.id === d.journey.startStepId);
  const interactive = d.journey.steps.filter((s) => ['start', 'task', 'approval'].includes(s.type) && s.channel !== 'system');
  const noForm = interactive.filter((s) => !s.formId || !byId.has(s.formId)).length;
  const fields = forms.flatMap((f) => f.sections.flatMap((sec) => sec.fields));
  const emptyForms = forms.filter((f) => !f.sections.some((sec) => sec.fields.length > 0)).length;
  const noAr = fields.filter((f) => !both(f.label)).length;
  const unbound = fields.filter((f) => !f.binding && !['readOnlyInfo', 'repeater'].includes(f.type)).length;
  return [
    item('startForm', { en: 'Build the application form for the first step', ar: 'أنشئ نموذج الطلب للخطوة الأولى' }, !!start?.formId && byId.has(start.formId), true),
    item('stepForms', { en: 'Give every human step a form', ar: 'أنشئ نموذجاً لكل خطوة بشرية' }, noForm === 0, true, { detail: missing(noForm) }),
    item('fields', { en: 'Add fields to every form', ar: 'أضف حقولاً لكل نموذج' }, forms.length > 0 && emptyForms === 0, true, {
      detail: emptyForms ? n(emptyForms, 'empty', 'فارغة') : undefined,
    }),
    item('arabic', { en: 'Label every field in Arabic', ar: 'أضف التسمية العربية لكل حقل' }, fields.length > 0 && noAr === 0, false, { detail: missing(noAr) }),
    item('binding', { en: 'Store every field in a Dataverse column', ar: 'اربط كل حقل بعمود في Dataverse' }, fields.length > 0 && unbound === 0, false, {
      detail: unbound ? n(unbound, 'unbound', 'غير مرتبطة') : undefined,
    }),
  ];
}

export function journeyChecks(d: ServiceDefinition): CheckItem[] {
  const issues = validateJourney(d);
  const errors = issues.filter((i) => i.severity === 'error').length;
  const warnings = issues.filter((i) => i.severity === 'warning').length;
  const ends = d.journey.steps.filter((s) => s.type === 'end');
  return [
    item('steps', { en: 'Lay out the steps after submission', ar: 'ارسم الخطوات بعد تقديم الطلب' }, humanSteps(d).length + d.journey.steps.filter((s) => s.type === 'automated').length > 0, true),
    item('errors', { en: 'Fix the journey errors', ar: 'أصلح أخطاء الرحلة' }, errors === 0, true, { detail: errors ? n(errors, 'errors', 'أخطاء') : undefined }),
    item(
      'outcomes',
      { en: 'End in both an approved and a rejected outcome', ar: 'اجعل للرحلة نهاية بالقبول وأخرى بالرفض' },
      ends.some((s) => (s.end?.result ?? 'success') === 'success') && ends.some((s) => s.end?.result && s.end.result !== 'success'),
      false,
    ),
    item('warnings', { en: 'Review the journey warnings', ar: 'راجع تنبيهات الرحلة' }, warnings === 0, false, {
      detail: warnings ? n(warnings, 'warnings', 'تنبيهات') : undefined,
    }),
  ];
}

export function rulesChecks(d: ServiceDefinition): CheckItem[] {
  const strategies = new Set((d.assignmentStrategies ?? []).map((a) => a.id));
  const policies = new Set((d.approvalPolicies ?? []).map((a) => a.id));
  // Approval steps route through their approval policy's levels, so a strategy is optional there.
  const unassigned = humanSteps(d).filter(
    (s) => !(s.assignmentStrategyId && strategies.has(s.assignmentStrategyId)) && !(s.type === 'approval' && s.approvalPolicyId),
  ).length;
  const approvals = d.journey.steps.filter((s) => s.type === 'approval');
  const noPolicy = approvals.filter((s) => !s.approvalPolicyId || !policies.has(s.approvalPolicyId)).length;
  const backOfficeHuman = humanSteps(d).filter((s) => s.channel === 'backoffice');
  const noSla = backOfficeHuman.filter((s) => !s.slaPolicyId).length;
  const notify = (d.actions ?? []).filter((a) => a.type === 'notify');
  const payments = d.journey.steps.filter((s) => s.type === 'payment');
  const checks = [
    item('assign', { en: 'Decide who gets each human step (assignment)', ar: 'حدد من يستلم كل خطوة بشرية (الإسناد)' }, humanSteps(d).length > 0 && unassigned === 0, true, {
      detail: missing(unassigned),
    }),
    item('sla', { en: 'Set the end-to-end SLA', ar: 'حدد مستوى الخدمة الكلي' }, has(d.sla?.serviceSlaPolicyId), false),
    item('stepSla', { en: 'Give back-office steps an SLA', ar: 'حدد مستوى خدمة لخطوات المكتب الخلفي' }, noSla === 0, false, { detail: missing(noSla) }),
    item('calendar', { en: 'Add a working calendar with holidays', ar: 'أضف تقويم عمل مع العطل' }, (d.sla?.calendars?.length ?? 0) > 0, false),
    item('notify', { en: 'Notify the applicant when the case is received and closed', ar: 'أشعر مقدم الطلب عند الاستلام والإغلاق' }, notify.length >= 2, false, {
      detail: { en: `${notify.length} notifications`, ar: `${notify.length} إشعارات` },
    }),
  ];
  if (approvals.length)
    checks.splice(1, 0, item('approval', { en: 'Give every approval step an approval policy', ar: 'حدد سياسة اعتماد لكل خطوة اعتماد' }, noPolicy === 0, true, { detail: missing(noPolicy) }));
  if (payments.length)
    checks.push(item('fees', { en: 'Define the fees the applicant pays', ar: 'حدد الرسوم التي يدفعها مقدم الطلب' }, (d.fees?.length ?? 0) > 0, true));
  return checks;
}

export function channelChecks(d: ServiceDefinition): CheckItem[] {
  const roles = d.org?.roles ?? [];
  const checks: CheckItem[] = [];
  if (usesPortal(d)) {
    const start = d.journey.steps.find((s) => s.id === d.journey.startStepId);
    const caseTable = d.data?.tables?.find((t) => t.isCaseTable)?.logicalName ?? d.metadata.primaryTable;
    const external = roles.filter((r) => r.audience === 'external');
    checks.push(
      item('portalStart', { en: 'Portal: applicants start the case on the portal', ar: 'البوابة: يبدأ مقدم الطلب من البوابة' }, start?.channel === 'portal', true, { to: '/journey' }),
      item('webRoles', { en: 'Portal: map the applicant role to a web role', ar: 'البوابة: اربط دور مقدم الطلب بدور ويب' }, external.length > 0 && external.every((r) => (r.webRoles?.length ?? 0) > 0), true, {
        to: '/org',
      }),
      item(
        'tablePerms',
        { en: 'Portal: let applicants read their own cases (table permissions)', ar: 'البوابة: اسمح لمقدم الطلب بقراءة طلباته (صلاحيات الجداول)' },
        external.some((r) => r.tablePermissions?.some((p) => !caseTable || p.table === caseTable)),
        true,
        { to: '/org' },
      ),
      item('preview', { en: 'Portal: preview the application in Arabic and English', ar: 'البوابة: عاين الطلب بالعربية والإنجليزية' }, false, false, {
        ack: 'portalPreview',
        to: '/forms',
      }),
    );
  }
  if (usesBackOffice(d)) {
    const bo = humanSteps(d).filter((s) => s.channel === 'backoffice');
    checks.push(
      item('boSteps', { en: 'Back office: staff have steps to work on', ar: 'المكتب الخلفي: للموظفين خطوات للعمل عليها' }, bo.length > 0, true, { to: '/journey' }),
      item('boForms', { en: 'Back office: every staff step has a form', ar: 'المكتب الخلفي: لكل خطوة موظف نموذج' }, bo.length > 0 && bo.every((s) => !!s.formId), true, { to: '/forms' }),
      item('queues', { en: 'Back office: teams with queues receive the work', ar: 'المكتب الخلفي: فرق بطوابير تستلم العمل' }, (d.org?.teams ?? []).some((t) => t.hasQueue), false, { to: '/org' }),
    );
  }
  return checks;
}

export function simulateChecks(): CheckItem[] {
  return [
    item('happy', { en: 'Run the main (approved) path', ar: 'شغّل المسار الرئيسي (القبول)' }, false, true, { ack: 'simHappy' }),
    item('reject', { en: 'Run a rejection or return-for-info path', ar: 'شغّل مسار الرفض أو طلب المعلومات' }, false, false, { ack: 'simReject' }),
    item('sla', { en: 'Check the SLA dates and fees look right', ar: 'تحقق من مواعيد مستوى الخدمة والرسوم' }, false, false, { ack: 'simSla' }),
  ];
}

export interface CheckContext {
  /** The open version is stored in the API and has no unsaved edits. */
  saved: boolean;
}

export function publishChecks(d: ServiceDefinition, ctx: CheckContext): CheckItem[] {
  const v = d.versioning;
  const logged = (v.changeLog ?? []).some((c) => c.version === v.version);
  return [
    item('saved', { en: 'Save the version (header, Save)', ar: 'احفظ الإصدار (زر الحفظ في الأعلى)' }, ctx.saved, true),
    item('changelog', { en: 'Describe what changed in this version', ar: 'صف ما تغير في هذا الإصدار' }, logged, false),
    item('review', { en: 'Send it for review and get it approved', ar: 'أرسله للمراجعة واحصل على الاعتماد' }, v.status === 'approved' || v.status === 'published', true),
    item('published', { en: 'Publish the version', ar: 'انشر الإصدار' }, v.status === 'published', false),
  ];
}

export function deployChecks(): CheckItem[] {
  return [
    item('plan', { en: 'Plan the deploy to Dev and read the changes', ar: 'خطط النشر إلى بيئة التطوير وراجع التغييرات' }, false, true, { ack: 'planned' }),
    item('deploy', { en: 'Deploy to Dev', ar: 'انشر إلى بيئة التطوير' }, false, true, { ack: 'deployed' }),
    item('export', { en: 'Export the solution for Test and Prod', ar: 'صدّر الحل لبيئتي الاختبار والإنتاج' }, false, false, { ack: 'exported' }),
  ];
}
