import { request } from '@/features/versions/versionsApi';

export type ChangeAction = 'Create' | 'Update' | 'Delete' | 'NoChange' | 'Reference' | 'Retain';
export type PlanSeverity = 'Info' | 'Warning' | 'Blocking';

export interface Environment {
  key: string;
  name: string;
  kind: string;
  url?: string;
  isProtected: boolean;
  /** Dataverse environment name (Settings) behind a Dataverse deploy target. */
  connection?: string | null;
}

export interface PlannedChange {
  action: ChangeAction;
  target: string;
  kind: string;
  key: string;
  displayName: string;
  changes: { property: string; from?: string; to?: string }[];
  note?: string;
}

export interface PlanWarning {
  severity: PlanSeverity;
  code: string;
  kind: string;
  key: string;
  message: string;
}

export interface PlanSummary {
  create: number;
  update: number;
  delete: number;
  unchanged: number;
  retained: number;
  warnings: number;
  blocking: number;
  drifted: number;
  hasChanges: boolean;
}

export interface DeploymentPlan {
  serviceKey: string;
  version: string;
  environment: string;
  liveStateRead: boolean;
  changes: PlannedChange[];
  warnings: PlanWarning[];
  summary: PlanSummary;
  canDeploy: boolean;
  requiresAcknowledgement: boolean;
}

export interface PlanResponse {
  jobId: string;
  fingerprint: string;
  plan: DeploymentPlan;
}

export interface DeployJob {
  id: string;
  serviceKey: string;
  version: string;
  environment: string;
  type: 'plan' | 'deploy';
  status: 'queued' | 'running' | 'succeeded' | 'failed';
  requestedBy?: string;
  createdAt: string;
  startedAt?: string;
  finishedAt?: string;
  error?: string;
  summary?: PlanSummary;
  logs: { seq: number; at: string; level: string; message: string }[];
}

const v = (key: string, version: string) => `/api/services/${encodeURIComponent(key)}/versions/${encodeURIComponent(version)}`;

export const deployApi = {
  environments: () => request<Environment[]>('/api/environments'),
  plan: (key: string, version: string, environment: string) =>
    request<PlanResponse>(`${v(key, version)}/plan?environment=${encodeURIComponent(environment)}`, { method: 'POST' }),
  deploy: (key: string, version: string, body: { environment: string; acknowledgeWarnings: boolean; allowDestructive: boolean; planJobId?: string }) =>
    request<DeployJob>(`${v(key, version)}/deploy`, { method: 'POST', body: JSON.stringify(body) }),
  job: (id: string) => request<DeployJob>(`/api/deployments/${id}`),
  jobs: (key: string) => request<DeployJob[]>(`/api/deployments?service=${encodeURIComponent(key)}`),
  /** Deployment bundle (solution + artifacts + pac settings), or with solutionOnly the importable solution zip. */
  exportUrl: (key: string, version: string, managed: boolean, solutionOnly = false) =>
    `${import.meta.env.VITE_API_BASE ?? ''}${v(key, version)}/export?managed=${managed}${solutionOnly ? '&format=solution' : ''}`,
};
