import type { LocalizedText } from '@/generated/serviceDefinition';
import type { Lang } from '@/shared/i18n';

/** Every label on the Rules & SLA tab, in English and Arabic. */
export const S = {
  title: { en: 'Rules & SLA', ar: 'القواعد ومستوى الخدمة' },
  subtitle: { en: 'Timers, escalation chains, auto-actions, notifications, assignment and visibility, per step.', ar: 'المؤقتات وسلاسل التصعيد والإجراءات التلقائية والإشعارات والإسناد والصلاحيات لكل خطوة.' },
  perStep: { en: 'Per step', ar: 'لكل خطوة' },
  calendars: { en: 'Calendars', ar: 'التقويمات' },
  fees: { en: 'Fees', ar: 'الرسوم' },
  templates: { en: 'Notification templates', ar: 'قوالب الإشعارات' },
  delegation: { en: 'Delegation', ar: 'التفويض' },
  variables: { en: 'Variables', ar: 'المتغيرات' },
  steps: { en: 'Steps', ar: 'الخطوات' },
  noSla: { en: 'no SLA', ar: 'بدون' },
  issues: { en: 'issues', ar: 'ملاحظات' },
  allGood: { en: 'All rules are consistent', ar: 'جميع القواعد متسقة' },

  // step sub-tabs
  slaTab: { en: 'SLA & escalation', ar: 'مستوى الخدمة والتصعيد' },
  assignTab: { en: 'Assignment', ar: 'الإسناد' },
  notifTab: { en: 'Notifications', ar: 'الإشعارات' },
  visTab: { en: 'Visibility', ar: 'الصلاحيات' },
  payTab: { en: 'Payment', ar: 'الدفع' },

  // SLA
  slaPolicy: { en: 'SLA policy', ar: 'سياسة مستوى الخدمة' },
  none: { en: 'None', ar: 'لا يوجد' },
  addSla: { en: 'Add SLA to this step', ar: 'إضافة مستوى خدمة لهذه الخطوة' },
  target: { en: 'Target', ar: 'المدة المستهدفة' },
  days: { en: 'Days', ar: 'أيام' },
  hours: { en: 'Hours', ar: 'ساعات' },
  calendar: { en: 'Working calendar', ar: 'تقويم العمل' },
  calendar247: { en: '24 × 7 (no calendar)', ar: 'على مدار الساعة' },
  pauseOn: { en: 'Pause while case status is', ar: 'إيقاف مؤقت عندما تكون حالة الطلب' },
  sharedPolicy: { en: 'Shared by steps:', ar: 'مشتركة مع الخطوات:' },
  onTrack: { en: 'On track', ar: 'ضمن المدة' },
  warning: { en: 'Warning', ar: 'تنبيه' },
  breached: { en: 'Breached · escalate', ar: 'تجاوز · تصعيد' },
  caseSla: { en: 'Whole-case SLA', ar: 'مستوى خدمة الطلب كاملاً' },
  noStepSla: { en: 'No SLA on this step. The whole-case clock still runs.', ar: 'لا يوجد مستوى خدمة لهذه الخطوة. مؤقت الطلب الكامل مستمر.' },

  // escalation
  chain: { en: 'Escalation chain and timeout actions', ar: 'سلسلة التصعيد وإجراءات انتهاء المهلة' },
  when: { en: 'When', ar: 'متى' },
  actions: { en: 'Actions', ar: 'الإجراءات' },
  addReminder: { en: '+ Reminder at % of SLA', ar: '+ تذكير عند نسبة' },
  addBreach: { en: '+ On breach', ar: '+ عند التجاوز' },
  addTimer: { en: '+ After a duration', ar: '+ بعد مدة' },
  atPercent: { en: 'At % of SLA', ar: 'عند نسبة من المدة' },
  onBreach: { en: 'On breach', ar: 'عند التجاوز' },
  after: { en: 'After', ar: 'بعد' },
  leaveStep: { en: 'Auto-action: leave the step', ar: 'إجراء تلقائي: مغادرة الخطوة' },
  goTo: { en: 'Go to step', ar: 'الانتقال إلى' },
  stay: { en: 'Stay on step', ar: 'البقاء في الخطوة' },
  remove: { en: 'Remove', ar: 'حذف' },
  newEscalation: { en: 'New escalation to…', ar: 'تصعيد جديد إلى…' },
  chooseAction: { en: 'Add action…', ar: 'إضافة إجراء…' },
  needsSla: { en: 'Add an SLA to use % reminders and breach actions.', ar: 'أضف مستوى خدمة لاستخدام التذكيرات والتجاوز.' },
  emptyChain: { en: 'No reminders or escalations yet.', ar: 'لا توجد تذكيرات أو تصعيدات.' },

  // assignment
  strategy: { en: 'Assignment strategy', ar: 'طريقة الإسناد' },
  newStrategy: { en: 'New strategy for this step', ar: 'طريقة جديدة لهذه الخطوة' },
  type: { en: 'Type', ar: 'النوع' },
  name: { en: 'Name', ar: 'الاسم' },
  user: { en: 'User', ar: 'المستخدم' },
  team: { en: 'Team', ar: 'الفريق' },
  role: { en: 'Role', ar: 'الدور' },
  queue: { en: 'Queue', ar: 'قائمة الانتظار' },
  claimMode: { en: 'Claim mode', ar: 'طريقة الاستلام' },
  direct: { en: 'Assign directly', ar: 'إسناد مباشر' },
  claim: { en: 'Team members claim', ar: 'استلام من قبل الأعضاء' },
  field: { en: 'Field path', ar: 'مسار الحقل' },
  value: { en: 'Value', ar: 'القيمة' },
  then: { en: 'Then use', ar: 'ثم استخدم' },
  default: { en: 'Default', ar: 'افتراضي' },
  addRow: { en: '+ Add row', ar: '+ إضافة صف' },
  previousStep: { en: 'Previous step', ar: 'الخطوة السابقة' },
  formula: { en: 'Formula', ar: 'المعادلة' },
  fallback: { en: 'Fallback strategy', ar: 'الطريقة البديلة' },
  allowReassign: { en: 'Allow reassign', ar: 'السماح بإعادة الإسناد' },
  useOoo: { en: 'Skip out-of-office users and use their delegate', ar: 'تخطي الغائبين واستخدام المفوض' },
  sharedStrategy: { en: 'Also used by:', ar: 'مستخدمة أيضاً في:' },
  approvalPolicy: { en: 'Approval policy', ar: 'سياسة الاعتماد' },
  mode: { en: 'Mode', ar: 'النمط' },
  levels: { en: 'Levels', ar: 'المستويات' },
  addLevel: { en: '+ Add level', ar: '+ إضافة مستوى' },
  onlyWhen: { en: 'Only when', ar: 'فقط عندما' },
  allowDelegation: { en: 'Approvers may delegate', ar: 'يمكن للمعتمدين التفويض' },
  commentOnReject: { en: 'Comment required on reject', ar: 'التعليق مطلوب عند الرفض' },
  committee: { en: 'Committee', ar: 'اللجنة' },
  quorum: { en: 'Quorum', ar: 'النصاب' },
  rejectRule: { en: 'Reject rule', ar: 'قاعدة الرفض' },
  chair: { en: 'Chair (casting vote)', ar: 'الرئيس (الصوت المرجح)' },

  // notifications
  trigger: { en: 'Trigger', ar: 'المشغل' },
  template: { en: 'Template', ar: 'القالب' },
  channels: { en: 'Channels', ar: 'القنوات' },
  recipients: { en: 'Recipients', ar: 'المستلمون' },
  stepEntered: { en: 'Step entered', ar: 'عند دخول الخطوة' },
  stepCompleted: { en: 'Step completed', ar: 'عند إتمام الخطوة' },
  outcome: { en: 'Outcome', ar: 'النتيجة' },
  addNotification: { en: '+ Add notification', ar: '+ إضافة إشعار' },
  newTemplate: { en: '+ New template', ar: '+ قالب جديد' },
  subject: { en: 'Subject', ar: 'الموضوع' },
  body: { en: 'Body', ar: 'النص' },
  templateKey: { en: 'Template key', ar: 'مفتاح القالب' },
  placeholders: { en: 'Placeholders such as {RequestNo}, {Company}, {Amount} are filled at runtime.', ar: 'يتم تعبئة المتغيرات مثل {RequestNo} و{Company} و{Amount} عند التشغيل.' },
  usedBy: { en: 'Used by', ar: 'مستخدم في' },
  unused: { en: 'Not used yet', ar: 'غير مستخدم' },
  noNotifications: { en: 'No notifications on this step.', ar: 'لا توجد إشعارات لهذه الخطوة.' },

  // visibility
  hidden: { en: 'Hidden', ar: 'مخفي' },
  read: { en: 'Read', ar: 'قراءة' },
  edit: { en: 'Edit', ar: 'تعديل' },
  visibilityHelp: { en: 'Compiled into Dataverse security roles and Power Pages table permissions.', ar: 'تُحوّل إلى أدوار الأمان في Dataverse وصلاحيات الجداول في Power Pages.' },
  noRoles: { en: 'No roles defined yet. Add them in the Org tab.', ar: 'لا توجد أدوار. أضفها من تبويب الهيكل التنظيمي.' },

  // payment + fees
  feesCharged: { en: 'Fees charged at this step', ar: 'الرسوم المحصلة في هذه الخطوة' },
  gateway: { en: 'Payment gateway', ar: 'بوابة الدفع' },
  methods: { en: 'Payment methods', ar: 'طرق الدفع' },
  currency: { en: 'Currency', ar: 'العملة' },
  paymentWindow: { en: 'Payment window', ar: 'مهلة الدفع' },
  successOutcome: { en: 'On success', ar: 'عند النجاح' },
  failureOutcome: { en: 'On failure', ar: 'عند الفشل' },
  notPayment: { en: 'Only payment steps collect fees. Change the step type in Journey.', ar: 'فقط خطوات الدفع تحصّل الرسوم. غيّر نوع الخطوة من تبويب الرحلة.' },
  amount: { en: 'Fixed amount', ar: 'مبلغ ثابت' },
  amountExpression: { en: 'or formula', ar: 'أو معادلة' },
  vat: { en: 'VAT %', ar: 'الضريبة ٪' },
  glCode: { en: 'GL code', ar: 'رمز الحساب' },
  addFee: { en: '+ Add fee', ar: '+ إضافة رسوم' },
  alwaysApplies: { en: 'Always applies', ar: 'تطبق دائماً' },
  tryIt: { en: 'Try the calculation', ar: 'جرّب الحساب' },
  total: { en: 'Total', ar: 'الإجمالي' },
  applies: { en: 'Applies', ar: 'تطبق' },
  skipped: { en: 'Skipped', ar: 'لا تطبق' },

  // calendars
  addCalendar: { en: '+ Add calendar', ar: '+ إضافة تقويم' },
  timeZone: { en: 'Time zone', ar: 'المنطقة الزمنية' },
  workingDays: { en: 'Working days', ar: 'أيام العمل' },
  start: { en: 'Start', ar: 'البداية' },
  end: { en: 'End', ar: 'النهاية' },
  holidays: { en: 'Holidays', ar: 'العطل' },
  addHoliday: { en: '+ Add holiday', ar: '+ إضافة عطلة' },
  date: { en: 'Date', ar: 'التاريخ' },
  usedIn: { en: 'Used by', ar: 'مستخدم في' },
  rulesCount: { en: 'rules', ar: 'قواعد' },
  hoursPerDay: { en: 'h per day', ar: 'ساعات يومياً' },

  // delegation
  outOfOffice: { en: 'Out of office', ar: 'خارج المكتب' },
  from: { en: 'From', ar: 'من' },
  until: { en: 'Until', ar: 'حتى' },
  delegateTo: { en: 'Delegate to', ar: 'التفويض إلى' },
  available: { en: 'Available', ar: 'متاح' },
  delegationHelp: {
    en: 'Assignment skips people who are out of office and gives the work to their delegate, when the strategy allows it.',
    ar: 'يتخطى الإسناد الغائبين ويسند العمل إلى المفوض عندما تسمح طريقة الإسناد بذلك.',
  },
  noUsers: { en: 'No users defined yet. Add them in the Org tab.', ar: 'لا يوجد مستخدمون. أضفهم من تبويب الهيكل التنظيمي.' },
  todayGoesTo: { en: 'Today goes to', ar: 'اليوم يُسند إلى' },
} satisfies Record<string, LocalizedText>;

export type StringKey = keyof typeof S;

export const label = (key: StringKey, lang: Lang): string => (lang === 'ar' ? S[key].ar : S[key].en);

const DAYS: Record<string, LocalizedText> = {
  mon: { en: 'Mon', ar: 'الإثنين' },
  tue: { en: 'Tue', ar: 'الثلاثاء' },
  wed: { en: 'Wed', ar: 'الأربعاء' },
  thu: { en: 'Thu', ar: 'الخميس' },
  fri: { en: 'Fri', ar: 'الجمعة' },
  sat: { en: 'Sat', ar: 'السبت' },
  sun: { en: 'Sun', ar: 'الأحد' },
};

const ASSIGNMENT: Record<string, LocalizedText> = {
  specificUser: { en: 'Specific user', ar: 'مستخدم محدد' },
  teamQueue: { en: 'Team queue', ar: 'قائمة فريق' },
  roundRobin: { en: 'Round-robin', ar: 'بالتناوب' },
  leastLoaded: { en: 'Least loaded', ar: 'الأقل حملاً' },
  byFieldValue: { en: 'By field value', ar: 'حسب قيمة حقل' },
  managerOfSubmitter: { en: "Submitter's manager", ar: 'مدير مقدم الطلب' },
  previousAssignee: { en: 'Previous assignee', ar: 'المسند السابق' },
  submitter: { en: 'Submitter (applicant)', ar: 'مقدم الطلب' },
  approvalChain: { en: 'Approval chain', ar: 'سلسلة الاعتماد' },
  system: { en: 'System', ar: 'النظام' },
  expression: { en: 'Formula', ar: 'معادلة' },
};

const CHANNELS: Record<string, LocalizedText> = {
  email: { en: 'Email', ar: 'بريد إلكتروني' },
  sms: { en: 'SMS', ar: 'رسالة نصية' },
  portal: { en: 'Portal', ar: 'البوابة' },
  teams: { en: 'Teams', ar: 'Teams' },
  push: { en: 'Push', ar: 'إشعار فوري' },
};

const METHODS: Record<string, LocalizedText> = {
  card: { en: 'Card', ar: 'بطاقة' },
  bankTransfer: { en: 'Bank transfer', ar: 'تحويل بنكي' },
  wallet: { en: 'Wallet', ar: 'محفظة' },
  cash: { en: 'Cash', ar: 'نقداً' },
  exemption: { en: 'Exemption', ar: 'إعفاء' },
};

const pick = (map: Record<string, LocalizedText>, key: string, lang: Lang) => (map[key] ? (lang === 'ar' ? map[key].ar : map[key].en) ?? key : key);
export const dayLabel = (d: string, lang: Lang) => pick(DAYS, d, lang);
export const assignmentLabel = (t: string, lang: Lang) => pick(ASSIGNMENT, t, lang);
export const channelLabel = (c: string, lang: Lang) => pick(CHANNELS, c, lang);
export const methodLabel = (m: string, lang: Lang) => pick(METHODS, m, lang);
