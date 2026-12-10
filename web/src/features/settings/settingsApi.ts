/** Client for /api/settings/dataverse. The client secret is write-only: the API never returns it. */
const base = import.meta.env.VITE_API_BASE ?? '';

export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly fieldErrors: Record<string, string[]> = {},
  ) {
    super(message);
  }
}

async function http<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`${base}${path}`, { ...init, headers: { 'Content-Type': 'application/json', ...(init?.headers ?? {}) } });
  if (!res.ok) {
    let detail = '';
    let errors: Record<string, string[]> = {};
    try {
      const body = (await res.json()) as { detail?: string; title?: string; errors?: Record<string, string[]> };
      detail = body.detail ?? body.title ?? '';
      errors = body.errors ?? {};
    } catch {
      /* no body */
    }
    throw new ApiError(detail || `${init?.method ?? 'GET'} ${path} failed: ${res.status}`, res.status, errors);
  }
  return res.status === 204 ? (undefined as T) : ((await res.json()) as T);
}

export interface EnvironmentView {
  name: string;
  displayName: string;
  stage?: string | null;
  url?: string | null;
  tenantId?: string | null;
  clientId?: string | null;
  hasSecret: boolean;
  clientSecretMask?: string | null;
  /** config = appsettings / user-secrets (read-only here), settings = saved from this screen, sample = offline. */
  source: 'config' | 'settings' | 'sample';
  editable: boolean;
  isConfigured: boolean;
  isDefault: boolean;
  updatedAt?: string | null;
  powerPagesSiteId?: string | null;
  powerPagesSiteName?: string | null;
}

export interface PowerPagesSite {
  id: string;
  name: string;
  model: 'enhanced' | 'standard';
}

export interface EnvironmentInput {
  name: string;
  displayName?: string;
  stage?: string;
  url: string;
  tenantId?: string;
  clientId: string;
  /** Blank on edit keeps the saved secret. */
  clientSecret?: string;
}

export interface TestResult {
  ok: boolean;
  message: string;
  userId?: string | null;
  organizationId?: string | null;
}

const root = '/api/settings/dataverse';

export const settingsApi = {
  list: () => http<EnvironmentView[]>(`${root}/environments`),
  create: (input: EnvironmentInput) => http<EnvironmentView>(`${root}/environments`, { method: 'POST', body: JSON.stringify(input) }),
  update: (name: string, input: EnvironmentInput) =>
    http<EnvironmentView>(`${root}/environments/${encodeURIComponent(name)}`, { method: 'PUT', body: JSON.stringify(input) }),
  remove: (name: string) => http<void>(`${root}/environments/${encodeURIComponent(name)}`, { method: 'DELETE' }),
  sites: (name: string) => http<PowerPagesSite[]>(`${root}/environments/${encodeURIComponent(name)}/sites`),
  setSite: (name: string, site: { siteId: string | null; siteName?: string }) =>
    http<EnvironmentView>(`${root}/environments/${encodeURIComponent(name)}/site`, { method: 'PUT', body: JSON.stringify(site) }),
  test: (input: Partial<EnvironmentInput>) => http<TestResult>(`${root}/test`, { method: 'POST', body: JSON.stringify(input) }),
};
