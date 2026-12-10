import type { Catalog, CatalogTable, DataverseStatus, DriftReport, OrgDirectory } from './dataverseApi';

/** Small slice of the API's sample environment, for tests. */
const tradeLicense: CatalogTable = {
  logicalName: 'vsd_tradelicense',
  displayName: { en: 'Trade license', ar: 'الرخصة التجارية' },
  isCustom: true,
  isManaged: false,
  primaryIdColumn: 'vsd_tradelicenseid',
  primaryNameColumn: 'vsd_name',
  ownership: 'userOrTeam',
  hasDetail: true,
  columns: [
    { logicalName: 'vsd_licensenumber', displayName: { en: 'License number' }, dataverseType: 'String', type: 'string', isCustom: true, required: false, maxLength: 50 },
    { logicalName: 'vsd_expirydate', displayName: { en: 'Expiry date' }, dataverseType: 'DateTime', type: 'datetime', isCustom: true, required: false },
    { logicalName: 'vsd_accountid', displayName: { en: 'Account' }, dataverseType: 'Lookup', type: 'lookup', isCustom: true, required: false, targets: ['account'] },
    { logicalName: 'vsd_lastinspection', displayName: { en: 'Last inspection' }, dataverseType: 'DateTime', type: 'date', isCustom: true, required: false },
    {
      logicalName: 'statuscode',
      displayName: { en: 'Status reason' },
      dataverseType: 'Status',
      type: 'choice',
      isCustom: false,
      required: false,
      options: [
        { value: 1, label: { en: 'Active', ar: 'نشط' }, state: 0 },
        { value: 2, label: { en: 'Inactive' }, state: 1 },
        { value: 100000001, label: { en: 'Suspended' }, state: 1 },
      ],
    },
  ],
  relationships: [{ schemaName: 'vsd_account_tradelicense', type: 'manyToOne', relatedTable: 'account', lookupColumn: 'vsd_accountid' }],
  forms: [{ id: 'f1', name: 'Trade license', type: 'main' }],
};

const payment: CatalogTable = {
  logicalName: 'vsd_payment',
  displayName: { en: 'Payment', ar: 'الدفع' },
  isCustom: true,
  isManaged: false,
  ownership: 'userOrTeam',
  hasDetail: true,
  columns: [{ logicalName: 'vsd_amount', displayName: { en: 'Amount' }, dataverseType: 'Money', type: 'money', isCustom: true, required: false }],
  relationships: [],
  forms: [],
};

const account: CatalogTable = { ...payment, logicalName: 'account', displayName: { en: 'Account' }, isCustom: false, columns: [], relationships: [{ schemaName: 'vsd_account_licenserenewal', type: 'oneToMany', relatedTable: 'vsd_licenserenewal' }] };

export const catalogFixture: Catalog = {
  summary: { environment: 'sample', syncedAt: new Date().toISOString(), tables: 3, tablesWithDetail: 3, columns: 6, choices: 0, forms: 1 },
  tables: [account, tradeLicense, payment],
  choices: [],
};

export const orgFixture: OrgDirectory = {
  businessUnits: [
    { id: 'b-root', name: 'Economic Development Department' },
    { id: 'b-lic', name: 'Licensing', parentId: 'b-root' },
    { id: 'b-n', name: 'North region', parentId: 'b-lic' },
    { id: 'b-s', name: 'South region', parentId: 'b-lic' },
  ],
  teams: [
    { id: 't-n', name: 'Reviewers – North', type: 'owner', businessUnitId: 'b-n', hasQueue: false, memberIds: [] },
    { id: 't-s', name: 'Reviewers – South', type: 'owner', businessUnitId: 'b-s', hasQueue: false, memberIds: [] },
    { id: 't-m', name: 'Licensing managers', type: 'owner', businessUnitId: 'b-lic', hasQueue: true, memberIds: [] },
    { id: 't-i', name: 'Inspectors', type: 'owner', businessUnitId: 'b-lic', hasQueue: true, memberIds: [] },
  ],
  securityRoles: ['Auditor (read only)', 'Director flag', 'Field inspector', 'Licensing manager'].map((name, i) => ({ id: `r${i}`, name, isCustom: true })),
  users: [
    { id: 'u1', name: 'Layla Nasser', openItems: 6 },
    { id: 'u2', name: 'Omar Saleh', openItems: 3 },
  ],
  webRoles: [{ id: 'w1', name: 'Authenticated Users' }],
};

export const statusFixture: DataverseStatus = {
  configured: false,
  defaultEnvironment: 'sample',
  environments: [{ name: 'sample', displayName: 'Sample (offline)', kind: 'sample', stage: 'dev', authType: 'none', isConfigured: true, isDefault: true }],
};

export const driftFixture: DriftReport = {
  environment: 'sample',
  syncedAt: new Date().toISOString(),
  errors: 0,
  warnings: 1,
  items: [
    {
      severity: 'warning',
      code: 'columnTypeChanged',
      area: 'data',
      target: 'vsd_tradelicense.vsd_expirydate',
      message: 'Column vsd_tradelicense.vsd_expirydate is Date and time in the environment but the design expects date.',
      expected: 'date',
      actual: 'datetime',
    },
    { severity: 'info', code: 'securityRoleCreated', area: 'org', target: 'reviewer', message: "Security role 'Licensing reviewer' will be created on deploy." },
  ],
};

/** fetch stub that answers the Dataverse endpoints with the fixtures. */
export function fakeFetch(): typeof fetch {
  return (async (input: RequestInfo | URL) => {
    const url = String(input);
    const body = url.endsWith('/status')
      ? statusFixture
      : url.endsWith('/sync')
        ? catalogFixture.summary
        : url.endsWith('/catalog')
          ? catalogFixture
          : url.endsWith('/org')
            ? orgFixture
            : url.endsWith('/drift')
              ? driftFixture
              : undefined;
    return body ? new Response(JSON.stringify(body), { status: 200 }) : new Response('{}', { status: 404 });
  }) as typeof fetch;
}
