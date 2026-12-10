import type {
  BusinessUnit,
  OrgModel,
  Role,
  ServiceDefinition,
  TablePermission,
  Team,
  User,
} from '@/generated/serviceDefinition';
import type { OrgDirectory, OrgTeam, OrgUser } from '../data/dataverseApi';

/** Pure helpers for the Org tab. Everything returns a new definition; nothing is mutated. */

export interface OrgIssue {
  severity: 'error' | 'warning';
  target: string;
  message: string;
}

const org = (def: ServiceDefinition): OrgModel => def.org ?? {};
const eq = (a?: string | null, b?: string | null) => !!a && !!b && a.toLowerCase() === b.toLowerCase();

function withOrg(def: ServiceDefinition, patch: Partial<OrgModel>): ServiceDefinition {
  return { ...def, org: { ...org(def), ...patch } };
}

/** The generated type says Date, but the JSON carries ISO date strings (yyyy-mm-dd). */
export const dateText = (d: unknown): string | undefined => (d == null || d === '' ? undefined : String(d).slice(0, 10));
const asDate = (s: string | undefined) => s as unknown as Date | undefined;

export function today(now = new Date()): string {
  return now.toISOString().slice(0, 10);
}

/** Unique camelCase id with a prefix, e.g. ("team", "Field agents") => "teamFieldAgents". */
export function newId(prefix: string, name: string, taken: string[]): string {
  const words = name.replace(/[^\p{L}\p{N} ]/gu, ' ').trim().split(/\s+/).filter(Boolean);
  const base = prefix + words.map((w) => w[0].toUpperCase() + w.slice(1).toLowerCase()).join('') || prefix;
  let id = /^[a-zA-Z][a-zA-Z0-9]*$/.test(base) ? base : `${prefix}${taken.length + 1}`;
  for (let i = 2; taken.includes(id); i++) id = `${base}${i}`;
  return id;
}

// ---------- business units ----------

export interface BuNode {
  bu: BusinessUnit;
  teams: Team[];
  children: BuNode[];
}

/** Business unit tree with the teams in each unit. Units whose parent is missing become roots. */
export function buTree(def: ServiceDefinition): BuNode[] {
  const bus = org(def).businessUnits ?? [];
  const teams = org(def).teams ?? [];
  const build = (bu: BusinessUnit, seen: Set<string>): BuNode => ({
    bu,
    teams: teams.filter((t) => t.businessUnitId === bu.id),
    children: bus.filter((c) => c.parentId === bu.id && !seen.has(c.id)).map((c) => build(c, new Set(seen).add(c.id))),
  });
  return bus.filter((b) => !b.parentId || !bus.some((p) => p.id === b.parentId)).map((b) => build(b, new Set([b.id])));
}

export function addBusinessUnit(def: ServiceDefinition, name: string, parentId?: string): ServiceDefinition {
  const bus = org(def).businessUnits ?? [];
  const bu: BusinessUnit = { id: newId('bu', name, bus.map((b) => b.id)), name, mode: 'owned', ...(parentId ? { parentId } : {}) };
  return withOrg(def, { businessUnits: [...bus, bu] });
}

// ---------- teams ----------

export function updateTeam(def: ServiceDefinition, id: string, fn: (t: Team) => Team): ServiceDefinition {
  return withOrg(def, { teams: (org(def).teams ?? []).map((t) => (t.id === id ? fn(t) : t)) });
}

export function addTeam(def: ServiceDefinition, team: Omit<Team, 'id' | 'mode'>): ServiceDefinition {
  const teams = org(def).teams ?? [];
  return withOrg(def, { teams: [...teams, { ...team, id: newId('team', team.name, teams.map((t) => t.id)), mode: 'owned' }] });
}

export function removeTeam(def: ServiceDefinition, id: string): ServiceDefinition {
  return withOrg(def, { teams: (org(def).teams ?? []).filter((t) => t.id !== id) });
}

export function findDirectoryTeam(team: Team, dir: OrgDirectory | undefined): OrgTeam | undefined {
  return dir?.teams.find((t) => (team.dataverseId ? t.id === team.dataverseId : eq(t.name, team.name)));
}

/** Binds a design team to an existing Dataverse team: membership then stays managed in Dataverse. */
export function bindTeam(def: ServiceDefinition, id: string, existing: OrgTeam): ServiceDefinition {
  return updateTeam(def, id, (t) => ({ ...t, mode: 'bound', dataverseId: existing.id, type: existing.type, hasQueue: existing.hasQueue || t.hasQueue }));
}

// ---------- users ----------

export function findDirectoryUser(user: User, dir: OrgDirectory | undefined): OrgUser | undefined {
  if (!dir) return undefined;
  return (
    (user.dataverseId && dir.users.find((u) => u.id === user.dataverseId)) ||
    (user.email && dir.users.find((u) => eq(u.email, user.email))) ||
    dir.users.find((u) => eq(u.name, user.name))
  );
}

export function isOutOfOffice(user: User | undefined, on = today()): boolean {
  const o = user?.outOfOffice;
  if (!o) return false;
  const from = dateText(o.from);
  const until = dateText(o.until);
  return (!from || from <= on) && (!until || until >= on);
}

export function setOutOfOffice(
  def: ServiceDefinition,
  userId: string,
  ooo: { from?: string; until?: string; delegateUserId?: string } | null,
): ServiceDefinition {
  return withOrg(def, {
    users: (org(def).users ?? []).map((u) => {
      if (u.id !== userId) return u;
      if (!ooo) {
        const { outOfOffice: _drop, ...rest } = u;
        return rest;
      }
      const next: NonNullable<User['outOfOffice']> = {};
      if (ooo.from) next.from = asDate(ooo.from);
      if (ooo.until) next.until = asDate(ooo.until);
      if (ooo.delegateUserId) next.delegateUserId = ooo.delegateUserId;
      return { ...u, outOfOffice: next };
    }),
  });
}

export function teamsOf(def: ServiceDefinition, userId: string): Team[] {
  return (org(def).teams ?? []).filter((t) => t.memberUserIds?.includes(userId));
}

/** People a user can delegate to: teammates first, then everyone else. */
export function delegateCandidates(def: ServiceDefinition, userId: string): User[] {
  const users = (org(def).users ?? []).filter((u) => u.id !== userId);
  const mates = new Set(teamsOf(def, userId).flatMap((t) => t.memberUserIds ?? []));
  return [...users.filter((u) => mates.has(u.id)), ...users.filter((u) => !mates.has(u.id))];
}

/**
 * Who actually receives work assigned to a user on a date: skips people who are out of office and
 * follows their delegate. Returns null (team queue) when the chain ends without anyone available.
 */
export function resolveAssignee(def: ServiceDefinition, userId: string, on = today()): { userId: string | null; chain: string[] } {
  const users = org(def).users ?? [];
  const chain = [userId];
  let current = users.find((u) => u.id === userId);
  while (current && isOutOfOffice(current, on)) {
    const next = current.outOfOffice?.delegateUserId;
    if (!next || chain.includes(next)) return { userId: null, chain };
    chain.push(next);
    current = users.find((u) => u.id === next);
  }
  return { userId: current ? current.id : null, chain };
}

// ---------- roles ----------

export function updateRole(def: ServiceDefinition, id: string, fn: (r: Role) => Role): ServiceDefinition {
  return withOrg(def, { roles: (org(def).roles ?? []).map((r) => (r.id === id ? fn(r) : r)) });
}

export function setPermission(def: ServiceDefinition, roleId: string, index: number, perm: TablePermission | null): ServiceDefinition {
  return updateRole(def, roleId, (r) => {
    const list = [...(r.tablePermissions ?? [])];
    if (perm === null) list.splice(index, 1);
    else if (index >= list.length) list.push(perm);
    else list[index] = perm;
    return { ...r, tablePermissions: list };
  });
}

/** Scope rules from Power Pages: contact/account need the relationship to the user's contact/account; parent needs the parent permission. */
export function permissionIssues(role: Role, p: TablePermission): string[] {
  const out: string[] = [];
  if (!p.table) out.push('Pick a table.');
  if (!p.privileges?.length) out.push('Grant at least one privilege.');
  if ((p.scope === 'contact' || p.scope === 'account' || p.scope === 'parent') && !p.relationship)
    out.push(`${p.scope} scope needs the relationship that links the table to the ${p.scope === 'parent' ? 'parent table' : `user's ${p.scope}`}.`);
  if (p.scope === 'parent') {
    if (!p.parentPermission) out.push('parent scope needs a parent permission.');
    else if (!(role.tablePermissions ?? []).some((x) => x !== p && x.name === p.parentPermission)) out.push(`Parent permission "${p.parentPermission}" is not defined on this role.`);
  }
  if (p.scope === 'global' && p.privileges?.some((x) => x === 'write' || x === 'delete') && role.audience === 'external')
    out.push('Global write or delete lets every portal user change every row.');
  return out;
}

// ---------- validation ----------

/** Reference and consistency checks for the whole org model. */
export function validateOrg(def: ServiceDefinition, on = today()): OrgIssue[] {
  const o = org(def);
  const issues: OrgIssue[] = [];
  const buIds = new Set((o.businessUnits ?? []).map((b) => b.id));
  const userIds = new Set((o.users ?? []).map((u) => u.id));
  const roleIds = new Set((o.roles ?? []).map((r) => r.id));
  const err = (target: string, message: string) => issues.push({ severity: 'error', target, message });
  const warn = (target: string, message: string) => issues.push({ severity: 'warning', target, message });

  for (const bu of o.businessUnits ?? []) if (bu.parentId && !buIds.has(bu.parentId)) err(bu.id, `Business unit "${bu.name}" has an unknown parent ${bu.parentId}.`);

  for (const t of o.teams ?? []) {
    if (t.businessUnitId && !buIds.has(t.businessUnitId)) err(t.id, `Team "${t.name}" is in an unknown business unit ${t.businessUnitId}.`);
    for (const m of t.memberUserIds ?? []) if (!userIds.has(m)) err(t.id, `Team "${t.name}" lists an unknown member ${m}.`);
    for (const r of t.roleIds ?? []) if (!roleIds.has(r)) err(t.id, `Team "${t.name}" has an unknown role ${r}.`);
    if (t.type === 'aadGroup' && !t.aadGroupId && t.mode === 'owned') warn(t.id, `Team "${t.name}" is an Entra group team without a group id.`);
  }

  for (const u of o.users ?? []) {
    if (u.businessUnitId && !buIds.has(u.businessUnitId)) err(u.id, `User "${u.name}" is in an unknown business unit ${u.businessUnitId}.`);
    for (const r of u.roleIds ?? []) if (!roleIds.has(r)) err(u.id, `User "${u.name}" has an unknown role ${r}.`);
    const ooo = u.outOfOffice;
    if (!ooo) continue;
    const from = dateText(ooo.from);
    const until = dateText(ooo.until);
    if (from && until && from > until) err(u.id, `Out of office for "${u.name}" ends before it starts.`);
    if (ooo.delegateUserId === u.id) err(u.id, `"${u.name}" cannot delegate to themselves.`);
    else if (ooo.delegateUserId && !userIds.has(ooo.delegateUserId)) err(u.id, `"${u.name}" delegates to an unknown user ${ooo.delegateUserId}.`);
    else if (isOutOfOffice(u, on) && resolveAssignee(def, u.id, on).userId === null)
      warn(u.id, `Work for "${u.name}" goes to the team queue: nobody in the delegation chain is available.`);
  }

  for (const r of o.roles ?? []) {
    if (r.audience === 'external' && !r.webRoles?.length) warn(r.id, `Portal role "${r.name.en}" has no Power Pages web role.`);
    if (r.audience !== 'external' && !r.dataverseSecurityRoles?.length) warn(r.id, `Back-office role "${r.name.en}" has no Dataverse security role.`);
    if (r.audience !== 'external' && r.tablePermissions?.length) warn(r.id, `Table permissions on "${r.name.en}" only apply to portal (web role) users.`);
    const names = (r.tablePermissions ?? []).map((p) => p.name).filter(Boolean);
    if (new Set(names).size !== names.length) err(r.id, `Role "${r.name.en}" has duplicate table permission names.`);
    for (const p of r.tablePermissions ?? []) for (const m of permissionIssues(r, p)) err(r.id, `${p.name ?? p.table}: ${m}`);
  }
  return issues;
}
