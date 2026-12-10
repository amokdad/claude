import type { Lang } from '@/shared/i18n';
import type { SimMessage } from './types';

/**
 * en/ar templates for the reason codes the engine emits.
 * Source of truth for codes: api/src/Vsd.Compiler/Simulation/SimMessages.cs — keep both in sync.
 * Unknown codes fall back to the server's English text.
 */
export const TEMPLATES: Record<string, { en: string; ar: string }> = {
  'case.started': { en: 'Case submitted by {who}.', ar: 'قدّم {who} الطلب.' },
  'case.notEligible': {
    en: 'The sample applicant does not meet the eligibility rule; the portal would block this submission.',
    ar: 'لا يستوفي مقدم الطلب التجريبي شرط الأهلية؛ ستمنع البوابة هذا التقديم.',
  },
  'assign.submitter': { en: 'Assigned to the applicant who submitted ({who}).', ar: 'أُسند إلى مقدم الطلب ({who}).' },
  'assign.system': { en: 'Automated step handled by the system.', ar: 'خطوة آلية ينفذها النظام.' },
  'assign.specificUser': { en: 'Specific user {user}.', ar: 'مستخدم محدد: {user}.' },
  'assign.roundRobin': { en: 'Round-robin in {team}: next in rotation is {user}.', ar: 'توزيع دوري في {team}: الدور على {user}.' },
  'assign.leastLoaded': { en: 'Least loaded in {team}: {user} has {load} open cases.', ar: 'الأقل عبئًا في {team}: لدى {user} {load} طلبات مفتوحة.' },
  'assign.teamQueue': {
    en: 'Placed in the {queue} queue; the first member to claim it owns it.',
    ar: 'وُضع في قائمة انتظار {queue}؛ يتولاه أول عضو يستلمه.',
  },
  'assign.byFieldValue': { en: '{field} = {value} → {strategy}.', ar: '{field} = {value} ← {strategy}.' },
  'assign.byFieldValueDefault': {
    en: '{field} = {value} matched no mapping → default {strategy}.',
    ar: '{field} = {value} لا يطابق أي قيمة ← الافتراضي {strategy}.',
  },
  'assign.manager': { en: 'Manager of the submitter: {user}.', ar: 'مدير مقدم الطلب: {user}.' },
  'assign.previous': { en: 'Same person as on {step}: {user}.', ar: 'نفس الشخص في {step}: {user}.' },
  'assign.expression': { en: 'Assignment expression returned {value}.', ar: 'أعاد تعبير الإسناد {value}.' },
  'assign.sticky': { en: 'Back to {user}, who handled this step before.', ar: 'يعود إلى {user} الذي تولى هذه الخطوة سابقًا.' },
  'assign.delegate': { en: '{user} is out of office, so it goes to the delegate {delegate}.', ar: '{user} خارج المكتب، لذا يذهب إلى المفوَّض {delegate}.' },
  'assign.skipOoo': { en: '{user} is out of office and was skipped.', ar: 'تم تخطي {user} لأنه خارج المكتب.' },
  'assign.oooNoDelegate': { en: '{user} is out of office and has no delegate; assigned anyway.', ar: '{user} خارج المكتب وليس له مفوَّض؛ أُسند إليه رغم ذلك.' },
  'assign.fallback': { en: '{strategy} found nobody → fallback {fallback}.', ar: 'لم تجد {strategy} أحدًا ← البديل {fallback}.' },
  'assign.none': { en: 'No assignee: {detail}.', ar: 'لا يوجد مكلَّف: {detail}.' },
  'outcome.chosen': { en: 'Outcome: {outcome}.', ar: 'النتيجة: {outcome}.' },
  'outcome.assumed': { en: 'No outcome chosen for visit {visit}; assumed {outcome}.', ar: 'لم تُختر نتيجة للزيارة {visit}؛ افتُرضت {outcome}.' },
  'outcome.invalid': { en: 'Outcome {outcome} does not exist on this step; used {fallback}.', ar: 'النتيجة {outcome} غير موجودة في هذه الخطوة؛ استُخدمت {fallback}.' },
  'decision.matched': { en: 'Rule {rule} matched → {to}.', ar: 'تطابقت القاعدة {rule} ← {to}.' },
  'decision.default': { en: 'No rule matched → default path to {to}.', ar: 'لم تتطابق أي قاعدة ← المسار الافتراضي إلى {to}.' },
  'decision.allMatches': { en: '{count} rules matched; all paths run in parallel.', ar: 'تطابقت {count} قواعد؛ تعمل كل المسارات بالتوازي.' },
  'transition.none': {
    en: 'No transition leaves this step for outcome {outcome}; the case is stuck.',
    ar: 'لا يوجد انتقال من هذه الخطوة للنتيجة {outcome}؛ الطلب متوقف.',
  },
  'split.branches': { en: 'Split into {count} parallel branches: {steps}.', ar: 'تفرع إلى {count} مسارات متوازية: {steps}.' },
  'join.released': { en: 'Join ({mode}): {arrived} of {expected} branches arrived → continue.', ar: 'دمج ({mode}): وصل {arrived} من {expected} مسارات ← متابعة.' },
  'join.timeout': { en: 'Join waited longer than {timeout} → {action}.', ar: 'انتظر الدمج أكثر من {timeout} ← {action}.' },
  'join.noSplit': { en: 'Join reached outside a parallel split; passing through.', ar: 'وصل إلى الدمج خارج تفرع متوازٍ؛ متابعة.' },
  'parallel.cancelled': { en: 'Branch cancelled: {why}.', ar: 'أُلغي المسار: {why}.' },
  'parallel.exit': { en: 'Loop-back from a parallel branch: the other branches are cancelled.', ar: 'عودة من مسار متوازٍ: أُلغيت المسارات الأخرى.' },
  'loop.exceeded': { en: 'Visited {visits} times, over the limit of {max} → {to}.', ar: 'زيارة رقم {visits} تتجاوز الحد {max} ← {to}.' },
  'timer.fired': { en: 'Timer {timer} fired after {after}; actions ran, the step continues.', ar: 'انطلق المؤقت {timer} بعد {after}؛ نُفذت الإجراءات وتستمر الخطوة.' },
  'timer.interrupt': { en: 'Timer {timer} fired after {after} before the step finished → {to}.', ar: 'انطلق المؤقت {timer} بعد {after} قبل انتهاء الخطوة ← {to}.' },
  'timer.wait': { en: 'Waits {duration}.', ar: 'ينتظر {duration}.' },
  'sla.due': { en: 'SLA {policy} ({target}): due {due}.', ar: 'اتفاقية الخدمة {policy} ({target}): الاستحقاق {due}.' },
  'sla.resumed': { en: 'SLA {policy} resumed with {remaining} working hours left.', ar: 'استؤنفت اتفاقية الخدمة {policy} مع بقاء {remaining} ساعة عمل.' },
  'sla.paused': { en: 'SLA {policy} paused by outcome {outcome}.', ar: 'أُوقفت اتفاقية الخدمة {policy} مؤقتًا بالنتيجة {outcome}.' },
  'sla.warning': { en: 'SLA {policy} passed {percent}%.', ar: 'تجاوزت اتفاقية الخدمة {policy} نسبة {percent}%.' },
  'sla.breached': { en: 'SLA {policy} breached: due {due}, finished {done}.', ar: 'خُرقت اتفاقية الخدمة {policy}: الاستحقاق {due}، الانتهاء {done}.' },
  'approval.levelSkipped': { en: 'Level {level} skipped: its condition is not met.', ar: 'تم تخطي المستوى {level}: شرطه غير متحقق.' },
  'approval.levelIncluded': { en: 'Level {level} required: its condition is met.', ar: 'المستوى {level} مطلوب: شرطه متحقق.' },
  'approval.levelDecision': { en: 'Level {level}: {user} → {decision}.', ar: 'المستوى {level}: {user} ← {decision}.' },
  'approval.notNeeded': { en: 'Level {level} not needed: an earlier level decided {decision}.', ar: 'المستوى {level} غير مطلوب: قرر مستوى سابق {decision}.' },
  'approval.noLevels': { en: 'No approval level applies; the step is handled as a single task.', ar: 'لا ينطبق أي مستوى اعتماد؛ تُعامل الخطوة كمهمة واحدة.' },
  'approval.committee': {
    en: 'Committee {team}: {approvals} approve, {rejects} reject, quorum {quorum} ({rule}) → {result}.',
    ar: 'اللجنة {team}: {approvals} موافقة، {rejects} رفض، النصاب {quorum} ({rule}) ← {result}.',
  },
  'approval.chairCasting': { en: 'Tie broken by the chair {user}.', ar: 'حسم الرئيس {user} التعادل.' },
  'automated.fallback': { en: 'Integration failed → fallback to {to}.', ar: 'فشل التكامل ← المسار البديل إلى {to}.' },
  'automated.ran': { en: 'Ran {count} automated action(s).', ar: 'نُفذ {count} إجراء آلي.' },
  'payment.invoice': { en: 'Invoice of {amount} {currency}: {fees}.', ar: 'فاتورة بمبلغ {amount} {currency}: {fees}.' },
  'subprocess.notSimulated': { en: 'Sub-process {name} starts here; its own steps are not simulated.', ar: 'تبدأ العملية الفرعية {name} هنا؛ لا تتم محاكاة خطواتها.' },
  'case.ended': { en: 'Case closed: {result}.', ar: 'أُغلق الطلب: {result}.' },
  'case.stuck': { en: 'The case cannot move on from here.', ar: 'لا يمكن للطلب المتابعة من هنا.' },
  'case.maxSteps': { en: 'Stopped after {max} steps; check for an endless loop.', ar: 'توقف بعد {max} خطوة؛ تحقق من وجود حلقة لا نهائية.' },
  'rule.error': { en: 'Rule error in {where}: {error}.', ar: 'خطأ في القاعدة {where}: {error}.' },
  'step.unknown': { en: 'Step {step} does not exist.', ar: 'الخطوة {step} غير موجودة.' },
  'calendar.timezone': { en: 'Time zone {tz} is unknown; using UTC.', ar: 'المنطقة الزمنية {tz} غير معروفة؛ يُستخدم UTC.' },
};

export function formatMessage(m: SimMessage, lang: Lang): string {
  const tpl = TEMPLATES[m.code];
  if (!tpl) return m.text;
  return tpl[lang].replace(/\{(\w+)\}/g, (all, key: string) => m.args[key] ?? all);
}

/** UI strings for the Simulate tab. */
export const UI = {
  title: { en: 'Simulate', ar: 'المحاكاة' },
  subtitle: {
    en: 'Run a sample application through the workflow and see the path, assignees, rules and actions it hits. Nothing is saved.',
    ar: 'شغّل طلبًا تجريبيًا عبر سير العمل وشاهد المسار والمكلفين والقواعد والإجراءات. لا يُحفظ شيء.',
  },
  sample: { en: 'Sample application', ar: 'طلب تجريبي' },
  applicant: { en: 'Applicant name', ar: 'اسم مقدم الطلب' },
  outcomes: { en: 'Decisions at each step', ar: 'القرارات في كل خطوة' },
  outcomesHint: { en: 'Add a visit to choose what happens when a step is reached again.', ar: 'أضف زيارة لتحديد ما يحدث عند الوصول إلى الخطوة مرة أخرى.' },
  addVisit: { en: 'Add visit', ar: 'إضافة زيارة' },
  visit: { en: 'Visit', ar: 'زيارة' },
  defaultOutcome: { en: 'Default', ar: 'افتراضي' },
  timing: { en: 'Timing and people', ar: 'التوقيت والأشخاص' },
  startAt: { en: 'Submitted at', ar: 'وقت التقديم' },
  stepDuration: { en: 'Time per human step', ar: 'المدة لكل خطوة بشرية' },
  durations: { en: 'Step durations (ISO 8601, e.g. P2D, PT4H)', ar: 'مدد الخطوات (ISO 8601 مثل P2D أو PT4H)' },
  outOfOffice: { en: 'Out of office', ar: 'خارج المكتب' },
  openCases: { en: 'Open cases', ar: 'الطلبات المفتوحة' },
  run: { en: 'Run simulation', ar: 'تشغيل المحاكاة' },
  running: { en: 'Running…', ar: 'جارٍ التشغيل…' },
  empty: { en: 'Set the sample values and press Run simulation.', ar: 'حدد القيم التجريبية ثم اضغط تشغيل المحاكاة.' },
  apiDown: {
    en: 'The simulator runs on the API. Start it with `cd api && dotnet run --project src/Vsd.Api`.',
    ar: 'تعمل المحاكاة على الواجهة البرمجية. شغّلها بالأمر `cd api && dotnet run --project src/Vsd.Api`.',
  },
  path: { en: 'Path taken', ar: 'المسار المتبع' },
  steps: { en: 'steps', ar: 'خطوات' },
  workingDays: { en: 'working days', ar: 'أيام عمل' },
  totalFee: { en: 'Total fee', ar: 'إجمالي الرسوم' },
  serviceSla: { en: 'End-to-end SLA', ar: 'اتفاقية الخدمة الكلية' },
  due: { en: 'due', ar: 'الاستحقاق' },
  breached: { en: 'breached', ar: 'مخروقة' },
  onTime: { en: 'on time', ar: 'في الموعد' },
  rules: { en: 'Rules', ar: 'القواعد' },
  actions: { en: 'Actions', ar: 'الإجراءات' },
  skipped: { en: 'skipped', ar: 'متخطى' },
  cancelled: { en: 'cancelled', ar: 'ملغى' },
  assumed: { en: 'assumed', ar: 'مفترض' },
  map: { en: 'Journey', ar: 'الرحلة' },
  warnings: { en: 'Warnings', ar: 'تنبيهات' },
  status: {
    completed: { en: 'Completed', ar: 'مكتمل' },
    stuck: { en: 'Stuck', ar: 'متوقف' },
    maxStepsExceeded: { en: 'Loop limit hit', ar: 'تجاوز حد الخطوات' },
    invalid: { en: 'Invalid definition', ar: 'تعريف غير صالح' },
  } as Record<string, { en: string; ar: string }>,
} as const;
