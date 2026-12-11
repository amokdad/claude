import type { ServiceDefinition } from '@/generated/serviceDefinition';

/** Client for the optional AI assistant endpoints (api/src/Vsd.Api/Endpoints/AiEndpoints.cs). */
const base = import.meta.env.VITE_API_BASE ?? '';

export type AiPage = 'journey' | 'forms' | 'rules' | 'org' | 'data' | 'simulate' | 'versions' | 'deploy' | 'new';

export interface AiSettingsView {
  configured: boolean;
  enabled: boolean;
  endpoint?: string | null;
  deployment?: string | null;
  apiVersion: string;
  hasKey: boolean;
  keyMask?: string | null;
  keyUnreadable: boolean;
  source: 'settings' | 'configuration';
  editable: boolean;
  updatedAt?: string | null;
}

export interface AiSettingsInput {
  endpoint: string;
  deployment: string;
  apiVersion?: string;
  /** Blank keeps the saved key. */
  apiKey?: string;
  enabled?: boolean;
}

export interface AiTurn {
  role: 'user' | 'assistant';
  content: string;
}

export interface AiChange {
  op: 'add' | 'remove' | 'replace' | 'move' | 'copy' | 'test';
  path: string;
  from?: string | null;
  before?: unknown;
  after?: unknown;
}

export interface AiIssue {
  severity: 'error' | 'warning';
  source: 'patch' | 'schema' | 'semantic';
  path: string;
  message: string;
}

export interface AssistResult {
  summary: string;
  changes: AiChange[];
  definition?: ServiceDefinition | null;
  canApply: boolean;
  issues: AiIssue[];
  attempts: number;
  promptTokens?: number | null;
  completionTokens?: number | null;
}

export class AiError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly fields: Record<string, string[]> = {},
  ) {
    super(message);
  }
}

async function call<T>(path: string, init?: RequestInit): Promise<T> {
  let res: Response;
  try {
    res = await fetch(`${base}${path}`, { ...init, headers: { 'Content-Type': 'application/json', ...(init?.headers ?? {}) } });
  } catch (e) {
    if (init?.signal?.aborted) throw e;
    throw new AiError('The API is not reachable.', 0);
  }
  if (res.status === 204) return undefined as T;
  let body: unknown;
  try {
    body = await res.json();
  } catch {
    body = undefined;
  }
  if (!res.ok) {
    const p = (body ?? {}) as { detail?: string; title?: string; errors?: Record<string, string[]> };
    const fields = p.errors ?? {};
    const first = Object.values(fields)[0]?.[0];
    throw new AiError(p.detail || first || p.title || `Request failed (${res.status})`, res.status, fields);
  }
  return body as T;
}

export const aiApi = {
  status: () => call<{ enabled: boolean }>('/api/ai/status'),
  getSettings: () => call<AiSettingsView>('/api/settings/ai'),
  saveSettings: (input: AiSettingsInput) => call<AiSettingsView>('/api/settings/ai', { method: 'PUT', body: JSON.stringify(input) }),
  deleteSettings: () => call<void>('/api/settings/ai', { method: 'DELETE' }),
  test: (input?: AiSettingsInput) =>
    call<{ ok: boolean; message: string }>('/api/settings/ai/test', { method: 'POST', body: JSON.stringify(input ?? {}) }),
  assist: (
    req: { definition: ServiceDefinition; page?: AiPage; prompt: string; focus?: string; history?: AiTurn[] },
    signal?: AbortSignal,
  ) => call<AssistResult>('/api/ai/assist', { method: 'POST', body: JSON.stringify(req), signal }),
};
