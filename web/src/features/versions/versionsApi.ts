/** Calls for the Versions tab. Kept in the feature folder (src/api/client.ts is shared). */
const base = import.meta.env.VITE_API_BASE ?? '';

export class ApiError extends Error {
  constructor(
    message: string,
    public status: number,
    public details?: unknown,
  ) {
    super(message);
  }
}

export async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`${base}${path}`, {
    ...init,
    headers: { 'Content-Type': 'application/json', 'X-User': 'designer', ...(init?.headers ?? {}) },
  });
  if (!res.ok) {
    let body: { error?: string; details?: unknown } = {};
    try {
      body = await res.json();
    } catch {
      /* not JSON */
    }
    throw new ApiError(body.error ?? `${init?.method ?? 'GET'} ${path} failed: ${res.status}`, res.status, body.details);
  }
  return (await res.json()) as T;
}

export type VersionStatus = 'Draft' | 'InReview' | 'Approved' | 'Published' | 'Retired';

export interface VersionInfo {
  version: string;
  status: VersionStatus;
  basedOnVersion?: string;
  inFlightPolicy?: string;
  createdAt: string;
  updatedAt: string;
  publishedAt?: string;
  createdBy?: string;
  editable: boolean;
  isCurrent: boolean;
  nextStatuses: VersionStatus[];
  liveIn: string[];
  summary?: string;
}

export interface DefinitionChange {
  area: string;
  id: string;
  change: 'Added' | 'Removed' | 'Changed';
  label?: string;
  properties: string[];
}

export interface AuditEntry {
  at: string;
  actor: string;
  version?: string;
  action: string;
  details?: string;
}

const svc = (key: string) => `/api/services/${encodeURIComponent(key)}`;

export const versionsApi = {
  list: (key: string) => request<VersionInfo[]>(`${svc(key)}/versions`),
  setStatus: (key: string, version: string, status: VersionStatus, comment?: string) =>
    request<VersionInfo>(`${svc(key)}/versions/${encodeURIComponent(version)}/status`, {
      method: 'POST',
      body: JSON.stringify({ status, comment }),
    }),
  newDraft: (key: string, from: string, version?: string) =>
    request<VersionInfo>(`${svc(key)}/versions/${encodeURIComponent(from)}/drafts`, {
      method: 'POST',
      body: JSON.stringify({ version }),
    }),
  diff: (key: string, from: string, to: string) =>
    request<DefinitionChange[]>(`${svc(key)}/diff?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`),
  audit: (key: string) => request<AuditEntry[]>(`${svc(key)}/audit`),
};
