import type { ServiceDefinition } from '@/generated/serviceDefinition';

/** Thin client for the .NET API (proxied at /api by Vite in dev). */
const base = import.meta.env.VITE_API_BASE ?? '';

async function http<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`${base}${path}`, {
    ...init,
    headers: { 'Content-Type': 'application/json', ...(init?.headers ?? {}) },
  });
  if (!res.ok) throw new Error(`${init?.method ?? 'GET'} ${path} failed: ${res.status}`);
  return (await res.json()) as T;
}

export interface ServiceSummary {
  key: string;
  code: string;
  name: { en: string; ar?: string };
  versions: { version: string; status: string; updatedAt: string }[];
}

export interface DefinitionIssue {
  severity: 'Error' | 'Warning' | 'Info' | number;
  code: string;
  path: string;
  message: string;
}

export const api = {
  listServices: () => http<ServiceSummary[]>('/api/services'),
  getService: (key: string) => http<ServiceDefinition>(`/api/services/${encodeURIComponent(key)}`),
  getVersion: (key: string, version: string) =>
    http<ServiceDefinition>(`/api/services/${encodeURIComponent(key)}/versions/${encodeURIComponent(version)}`),
  saveVersion: (def: ServiceDefinition) =>
    http<{ issues: DefinitionIssue[] }>(
      `/api/services/${encodeURIComponent(def.metadata.id)}/versions/${encodeURIComponent(def.versioning.version)}`,
      { method: 'PUT', body: JSON.stringify(def) },
    ),
  /** Like saveVersion, but returns validation issues and errors instead of throwing. */
  trySaveVersion: async (def: ServiceDefinition) => {
    const res = await fetch(
      `${base}/api/services/${encodeURIComponent(def.metadata.id)}/versions/${encodeURIComponent(def.versioning.version)}`,
      { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(def) },
    );
    let body: { issues?: DefinitionIssue[]; error?: string } = {};
    try {
      body = (await res.json()) as typeof body;
    } catch {
      /* no body */
    }
    return { ok: res.ok, status: res.status, issues: body.issues, error: body.error };
  },
  validate: (def: ServiceDefinition) =>
    http<{ valid: boolean; issues: DefinitionIssue[] }>('/api/definitions/validate', { method: 'POST', body: JSON.stringify(def) }),
  compile: (def: ServiceDefinition, targets?: string[]) =>
    http<unknown>(`/api/definitions/compile${targets?.length ? `?targets=${targets.join(',')}` : ''}`, {
      method: 'POST',
      body: JSON.stringify(def),
    }),
};
