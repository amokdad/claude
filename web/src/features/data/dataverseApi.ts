import type { ColumnType, ServiceDefinition } from '@/generated/serviceDefinition';

/**
 * Client for /api/dataverse (owned by the Org & Data workstream). Shapes mirror
 * api/src/Vsd.Dataverse/CatalogModels.cs. Everything here is read-only against Dataverse.
 */
const base = import.meta.env.VITE_API_BASE ?? '';

async function http<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`${base}${path}`, { ...init, headers: { 'Content-Type': 'application/json', ...(init?.headers ?? {}) } });
  if (!res.ok) {
    let detail = '';
    try {
      const body = (await res.json()) as { detail?: string; error?: string };
      detail = body.detail ?? body.error ?? '';
    } catch {
      /* no body */
    }
    throw new Error(detail || `${init?.method ?? 'GET'} ${path} failed: ${res.status}`);
  }
  return (await res.json()) as T;
}

export interface CatalogLabel {
  en?: string | null;
  ar?: string | null;
}
export interface CatalogOption {
  value: number;
  label: CatalogLabel;
  state?: number | null;
}
export interface CatalogColumn {
  logicalName: string;
  displayName: CatalogLabel;
  dataverseType: string;
  type: ColumnType | null;
  isCustom: boolean;
  required: boolean;
  maxLength?: number | null;
  precision?: number | null;
  targets?: string[] | null;
  optionSetName?: string | null;
  isGlobalOptionSet?: boolean | null;
  options?: CatalogOption[] | null;
  autoNumberFormat?: string | null;
}
export interface CatalogRelationship {
  schemaName: string;
  type: 'manyToOne' | 'oneToMany' | 'manyToMany';
  relatedTable: string;
  lookupColumn?: string | null;
}
export interface CatalogForm {
  id: string;
  name: string;
  type: 'main' | 'quickCreate' | 'quickView' | 'card' | 'other';
}
export interface CatalogTable {
  logicalName: string;
  displayName: CatalogLabel;
  isCustom: boolean;
  isManaged: boolean;
  primaryIdColumn?: string | null;
  primaryNameColumn?: string | null;
  ownership: 'userOrTeam' | 'organization';
  hasDetail: boolean;
  columns: CatalogColumn[];
  relationships: CatalogRelationship[];
  forms: CatalogForm[];
}
export interface CatalogChoice {
  name: string;
  displayName: CatalogLabel;
  isCustom: boolean;
  options: CatalogOption[];
}
export interface CatalogSummary {
  environment: string;
  syncedAt: string;
  tables: number;
  tablesWithDetail: number;
  columns: number;
  choices: number;
  forms: number;
}
export interface Catalog {
  summary: CatalogSummary;
  tables: CatalogTable[];
  choices: CatalogChoice[];
}

export interface DataverseEnvironment {
  name: string;
  displayName: string;
  kind: 'dataverse' | 'sample';
  stage?: string | null;
  url?: string | null;
  authType: string;
  isConfigured: boolean;
  isDefault: boolean;
}
export interface DataverseStatus {
  configured: boolean;
  defaultEnvironment: string | null;
  environments: DataverseEnvironment[];
}

export interface OrgBusinessUnit {
  id: string;
  name: string;
  parentId?: string | null;
}
export interface OrgTeam {
  id: string;
  name: string;
  type: 'owner' | 'access' | 'aadGroup';
  businessUnitId?: string | null;
  hasQueue: boolean;
  aadGroupId?: string | null;
  memberIds: string[];
}
export interface OrgSecurityRole {
  id: string;
  name: string;
  isCustom: boolean;
}
export interface OrgUser {
  id: string;
  name: string;
  email?: string | null;
  title?: string | null;
  businessUnitId?: string | null;
  openItems: number;
}
export interface OrgWebRole {
  id: string;
  name: string;
  website?: string | null;
}
export interface OrgDirectory {
  businessUnits: OrgBusinessUnit[];
  teams: OrgTeam[];
  securityRoles: OrgSecurityRole[];
  users: OrgUser[];
  webRoles: OrgWebRole[];
}

export type DriftSeverity = 'error' | 'warning' | 'info';
export interface DriftItem {
  severity: DriftSeverity;
  code: string;
  area: 'data' | 'org';
  target: string;
  message: string;
  expected?: string | null;
  actual?: string | null;
}
export interface DriftReport {
  environment: string;
  syncedAt: string;
  items: DriftItem[];
  errors: number;
  warnings: number;
}

const env = (name: string) => `/api/dataverse/environments/${encodeURIComponent(name)}`;

export const dataverseApi = {
  status: () => http<DataverseStatus>('/api/dataverse/status'),
  sync: (environment: string, tables?: string[]) =>
    http<CatalogSummary>(`${env(environment)}/sync`, { method: 'POST', body: JSON.stringify({ tables }) }),
  catalog: (environment: string) => http<Catalog>(`${env(environment)}/catalog`),
  org: (environment: string) => http<OrgDirectory>(`${env(environment)}/org`),
  drift: (environment: string, def: ServiceDefinition) =>
    http<DriftReport>(`${env(environment)}/drift`, { method: 'POST', body: JSON.stringify(def) }),
};

/** Picks a label in the current language from a Dataverse label. */
export function catalogLabel(label: CatalogLabel | undefined, lang: 'en' | 'ar'): string {
  return (lang === 'ar' ? label?.ar : undefined) || label?.en || '';
}
