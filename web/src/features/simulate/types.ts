import type { LocalizedText } from '@/generated/serviceDefinition';

/** Mirrors Vsd.Compiler.Simulation.SimulationInput (camelCase JSON). */
export interface SimulationInput {
  data?: Record<string, unknown>;
  outcomes?: Record<string, string[]>;
  durations?: Record<string, string>;
  defaultStepDuration?: string;
  startAt?: string;
  workload?: Record<string, number>;
  outOfOfficeUserIds?: string[];
  maxSteps?: number;
}

export interface SimMessage {
  code: string;
  args: Record<string, string>;
  text: string;
}

export interface RuleTrace {
  op: string;
  result: boolean;
  left?: string | null;
  operator?: string | null;
  actual?: unknown;
  expected?: unknown;
  rightRef?: string | null;
  expression?: string | null;
  description?: string | null;
  error?: string | null;
  children?: RuleTrace[] | null;
  text: string;
}

export interface RuleCheck {
  source: 'transition' | 'level' | 'action' | 'fee' | 'eligibility' | string;
  id?: string | null;
  label?: LocalizedText | null;
  matched: boolean;
  trace: RuleTrace;
}

export interface Assignee {
  kind: 'user' | 'queue' | 'applicant' | 'system' | 'none';
  id?: string | null;
  name?: string | null;
  teamId?: string | null;
  strategyId?: string | null;
  delegatedFromUserId?: string | null;
}

export interface ActionFired {
  actionId: string;
  name?: string | null;
  type?: string | null;
  trigger: 'onEnter' | 'onExit' | 'automated' | 'timer' | 'slaWarning' | 'slaBreach' | string;
  skipped: boolean;
  detail?: string | null;
}

export interface SlaInfo {
  policyId: string;
  name?: string | null;
  target?: string | null;
  calendarId?: string | null;
  startedAt: string;
  dueAt: string;
  completedAt?: string | null;
  breached: boolean;
  pausedMinutes: number;
  usedPercent: number;
}

export interface CommitteeVote {
  userId: string;
  name?: string | null;
  vote: string;
  isChair: boolean;
}

export interface ApprovalLevelTrace {
  levelId: string;
  name?: LocalizedText | null;
  included: boolean;
  when?: RuleTrace | null;
  assignee?: Assignee | null;
  decision?: string | null;
  votes?: CommitteeVote[] | null;
  decidedAt?: string | null;
}

export interface TraceEntry {
  seq: number;
  kind: 'step' | 'cancel' | 'end';
  stepId?: string | null;
  stepType?: string | null;
  stepName?: LocalizedText | null;
  branch?: string | null;
  visit: number;
  enteredAt: string;
  completedAt: string;
  status?: string | null;
  outcomeId?: string | null;
  outcomeLabel?: LocalizedText | null;
  outcomeAssumed: boolean;
  assignee?: Assignee | null;
  reasons: SimMessage[];
  rules: RuleCheck[];
  actions: ActionFired[];
  sla?: SlaInfo | null;
  approval?: ApprovalLevelTrace[] | null;
  next: { transitionId?: string | null; toStepId: string }[];
}

export interface FeeLine {
  feeId: string;
  name?: LocalizedText | null;
  applies: boolean;
  amount: number;
  vat: number;
  currency?: string | null;
}

export interface SimulationResult {
  status: 'completed' | 'stuck' | 'maxStepsExceeded' | 'invalid';
  endStepId?: string | null;
  endResult?: string | null;
  caseStatus?: string | null;
  startedAt: string;
  finishedAt: string;
  workingDays: number;
  timeZone?: string | null;
  trace: TraceEntry[];
  path: { stepIds: string[]; transitionIds: string[] };
  variables: Record<string, unknown>;
  fees: FeeLine[];
  totalFee: number;
  currency?: string | null;
  serviceSla?: SlaInfo | null;
  warnings: SimMessage[];
}
