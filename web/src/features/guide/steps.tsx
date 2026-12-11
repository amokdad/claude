import type { ReactElement } from 'react';
import {
  bundleIcon,
  BranchForkFilled,
  BranchForkRegular,
  CloudArrowUpFilled,
  CloudArrowUpRegular,
  DatabaseFilled,
  DatabaseRegular,
  FlowchartFilled,
  FlowchartRegular,
  FormFilled,
  FormRegular,
  GlobePersonFilled,
  GlobePersonRegular,
  HistoryFilled,
  HistoryRegular,
  InfoFilled,
  InfoRegular,
  PeopleTeamFilled,
  PeopleTeamRegular,
  PlayFilled,
  PlayRegular,
  TagMultipleFilled,
  TagMultipleRegular,
} from '@fluentui/react-icons';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import type { AiPage } from '@/features/ai/aiApi';
import {
  basicsChecks,
  channelChecks,
  dataChecks,
  deployChecks,
  formChecks,
  journeyChecks,
  orgChecks,
  publishChecks,
  rulesChecks,
  simulateChecks,
  statusChecks,
  type CheckContext,
  type CheckItem,
  type T,
} from './checks';

const Basics = bundleIcon(InfoFilled, InfoRegular);
const Statuses = bundleIcon(TagMultipleFilled, TagMultipleRegular);
const Org = bundleIcon(PeopleTeamFilled, PeopleTeamRegular);
const Data = bundleIcon(DatabaseFilled, DatabaseRegular);
const Forms = bundleIcon(FormFilled, FormRegular);
const Journey = bundleIcon(FlowchartFilled, FlowchartRegular);
const Rules = bundleIcon(BranchForkFilled, BranchForkRegular);
const Channels = bundleIcon(GlobePersonFilled, GlobePersonRegular);
const Simulate = bundleIcon(PlayFilled, PlayRegular);
const Versions = bundleIcon(HistoryFilled, HistoryRegular);
const Deploy = bundleIcon(CloudArrowUpFilled, CloudArrowUpRegular);

/**
 * One stage of the guided path. Each stage reuses an existing designer page (its route), so
 * experts can still open any page directly from the sidebar in either mode.
 */
export interface WizardStep {
  id: string;
  /** Route segment of the page that edits this stage. */
  route: string;
  label: T;
  /** One line: what this stage is for and what "done" looks like. */
  goal: T;
  icon: ReactElement;
  activeIcon: ReactElement;
  phase: 'define' | 'design' | 'ship';
  /** AI page context and a starter prompt for "Ask AI" on this stage. */
  ai: { page?: AiPage; prompt: T };
  checks: (d: ServiceDefinition, ctx: CheckContext) => CheckItem[];
}

export const PHASES: { id: WizardStep['phase']; label: T }[] = [
  { id: 'define', label: { en: 'Define', ar: 'التعريف' } },
  { id: 'design', label: { en: 'Design', ar: 'التصميم' } },
  { id: 'ship', label: { en: 'Test and release', ar: 'الاختبار والإصدار' } },
];

export const WIZARD: WizardStep[] = [
  {
    id: 'basics',
    route: 'basics',
    label: { en: 'Basics', ar: 'المعلومات الأساسية' },
    goal: { en: 'Name the service, who it is for and how people reach it.', ar: 'سمِّ الخدمة وحدد المستفيدين وقنوات الوصول إليها.' },
    icon: <Basics />,
    activeIcon: <Basics filled />,
    phase: 'define',
    ai: { prompt: { en: 'Write an English and Arabic description for this service', ar: 'اكتب وصفاً للخدمة بالعربية والإنجليزية' } },
    checks: basicsChecks,
  },
  {
    id: 'statuses',
    route: 'statuses',
    label: { en: 'Statuses', ar: 'الحالات' },
    goal: { en: 'List the statuses a case moves through, and which ones the applicant sees.', ar: 'حدد الحالات التي يمر بها الطلب وما يراه مقدم الطلب منها.' },
    icon: <Statuses />,
    activeIcon: <Statuses filled />,
    phase: 'define',
    ai: { page: 'journey', prompt: { en: 'Suggest case statuses for this service and set them on each step', ar: 'اقترح حالات الطلب لهذه الخدمة وحددها لكل خطوة' } },
    checks: statusChecks,
  },
  {
    id: 'org',
    route: 'org',
    label: { en: 'Org and roles', ar: 'الهيكل والأدوار' },
    goal: { en: 'Who works on the service: roles, teams and the people in them.', ar: 'من يعمل على الخدمة: الأدوار والفرق والأشخاص.' },
    icon: <Org />,
    activeIcon: <Org filled />,
    phase: 'define',
    ai: { page: 'org', prompt: { en: 'Add the roles and teams this service needs', ar: 'أضف الأدوار والفرق التي تحتاجها هذه الخدمة' } },
    checks: orgChecks,
  },
  {
    id: 'data',
    route: 'data',
    label: { en: 'Data', ar: 'البيانات' },
    goal: { en: 'Where the case is stored in Dataverse, plus shared choices and variables.', ar: 'أين يُحفظ الطلب في Dataverse، والخيارات والمتغيرات المشتركة.' },
    icon: <Data />,
    activeIcon: <Data filled />,
    phase: 'design',
    ai: { page: 'data', prompt: { en: 'Create the case table and map the statuses to status reasons', ar: 'أنشئ جدول الطلبات واربط الحالات بأسباب الحالة' } },
    checks: dataChecks,
  },
  {
    id: 'forms',
    route: 'forms',
    label: { en: 'Forms', ar: 'النماذج' },
    goal: { en: 'What the applicant fills in, and what staff see on each step.', ar: 'ما يملؤه مقدم الطلب وما يراه الموظف في كل خطوة.' },
    icon: <Forms />,
    activeIcon: <Forms filled />,
    phase: 'design',
    ai: { page: 'forms', prompt: { en: 'Draft the application form with the usual applicant fields and attachments', ar: 'صمم نموذج الطلب مع حقول مقدم الطلب المعتادة والمرفقات' } },
    checks: formChecks,
  },
  {
    id: 'journey',
    route: 'journey',
    label: { en: 'Journey', ar: 'الرحلة' },
    goal: { en: 'The steps after submission: reviews, decisions, approvals and outcomes.', ar: 'الخطوات بعد التقديم: المراجعات والقرارات والاعتمادات والنتائج.' },
    icon: <Journey />,
    activeIcon: <Journey filled />,
    phase: 'design',
    ai: { page: 'journey', prompt: { en: 'Add a review step, a manager approval and a rejection path', ar: 'أضف خطوة مراجعة واعتماد المدير ومسار رفض' } },
    checks: journeyChecks,
  },
  {
    id: 'rules',
    route: 'rules',
    label: { en: 'Rules, SLA and notifications', ar: 'القواعد ومستوى الخدمة والإشعارات' },
    goal: { en: 'Who gets each task, how fast it must be done, fees, and who is notified.', ar: 'من يستلم كل مهمة، ومدة إنجازها، والرسوم، ومن يتم إشعاره.' },
    icon: <Rules />,
    activeIcon: <Rules filled />,
    phase: 'design',
    ai: { page: 'rules', prompt: { en: 'Give every back-office step a 3 working day SLA and notify the applicant on submit and close', ar: 'اجعل مستوى الخدمة 3 أيام عمل لكل خطوة في المكتب الخلفي وأشعر مقدم الطلب عند التقديم والإغلاق' } },
    checks: rulesChecks,
  },
  {
    id: 'channels',
    route: 'channels',
    label: { en: 'Portal and back office', ar: 'البوابة والمكتب الخلفي' },
    goal: { en: 'Check what applicants get on Power Pages and what staff get in Dynamics.', ar: 'تحقق مما يحصل عليه مقدم الطلب في البوابة وما يحصل عليه الموظف في Dynamics.' },
    icon: <Channels />,
    activeIcon: <Channels filled />,
    phase: 'design',
    ai: { page: 'org', prompt: { en: 'Give the applicant role a web role and read access to their own cases', ar: 'امنح دور مقدم الطلب دور ويب وصلاحية قراءة طلباته' } },
    checks: channelChecks,
  },
  {
    id: 'simulate',
    route: 'simulate',
    label: { en: 'Simulate', ar: 'المحاكاة' },
    goal: { en: 'Run sample cases end to end before anyone deploys.', ar: 'شغّل حالات تجريبية من البداية للنهاية قبل النشر.' },
    icon: <Simulate />,
    activeIcon: <Simulate filled />,
    phase: 'ship',
    ai: { page: 'simulate', prompt: { en: 'Which paths should I test for this service?', ar: 'ما المسارات التي يجب أن أختبرها لهذه الخدمة؟' } },
    checks: () => simulateChecks(),
  },
  {
    id: 'publish',
    route: 'versions',
    label: { en: 'Review and publish', ar: 'المراجعة والإصدار' },
    goal: { en: 'Save, review, approve and publish this version.', ar: 'احفظ وراجع واعتمد وانشر هذا الإصدار.' },
    icon: <Versions />,
    activeIcon: <Versions filled />,
    phase: 'ship',
    ai: { page: 'versions', prompt: { en: 'Write the change log entry for this version', ar: 'اكتب ملخص التغييرات لهذا الإصدار' } },
    checks: publishChecks,
  },
  {
    id: 'deploy',
    route: 'deploy',
    label: { en: 'Deploy', ar: 'النشر' },
    goal: { en: 'Plan and deploy to Dev, then export for Test and Prod.', ar: 'خطط وانشر إلى بيئة التطوير ثم صدّر لبيئتي الاختبار والإنتاج.' },
    icon: <Deploy />,
    activeIcon: <Deploy filled />,
    phase: 'ship',
    ai: { page: 'deploy', prompt: { en: 'What will this deploy create in Dataverse?', ar: 'ماذا سينشئ هذا النشر في Dataverse؟' } },
    checks: () => deployChecks(),
  },
];

export type StepState = 'done' | 'inProgress' | 'todo';

export interface StepResult {
  step: WizardStep;
  index: number;
  items: CheckItem[];
  requiredLeft: number;
  recommendedLeft: number;
  done: number;
  total: number;
  state: StepState;
}

/** Applies acknowledgements (items the designer ticked) and summarises one stage. */
export function evaluate(step: WizardStep, index: number, d: ServiceDefinition, ctx: CheckContext, acks: ReadonlySet<string>): StepResult {
  const items = step.checks(d, ctx).map((i) => (i.ack && acks.has(i.ack) ? { ...i, done: true } : i));
  const done = items.filter((i) => i.done).length;
  const requiredLeft = items.filter((i) => i.required && !i.done).length;
  const recommendedLeft = items.filter((i) => !i.required && !i.done).length;
  const state: StepState = requiredLeft === 0 ? 'done' : done > 0 ? 'inProgress' : 'todo';
  return { step, index, items, requiredLeft, recommendedLeft, done, total: items.length, state };
}

/** The stage a route belongs to: "/forms/x" -> forms. */
export const stepForPath = (pathname: string) => {
  const seg = pathname.split('/').filter(Boolean)[0];
  return WIZARD.findIndex((s) => s.route === seg);
};
