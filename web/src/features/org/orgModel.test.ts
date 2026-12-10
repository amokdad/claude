import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { bundledSample } from '@/state/DefinitionContext';
import { orgFixture } from '../data/testFixtures';
import {
  addBusinessUnit,
  addTeam,
  bindTeam,
  buTree,
  delegateCandidates,
  findDirectoryTeam,
  findDirectoryUser,
  isOutOfOffice,
  newId,
  permissionIssues,
  resolveAssignee,
  setOutOfOffice,
  validateOrg,
} from './orgModel';

const user = (def: ServiceDefinition, id: string) => def.org!.users!.find((u) => u.id === id)!;

describe('orgModel', () => {
  it('the sample org has no errors', () => {
    expect(validateOrg(bundledSample, '2026-12-10').filter((i) => i.severity === 'error')).toEqual([]);
  });

  it('builds the business unit tree with teams', () => {
    const [root] = buTree(bundledSample);
    expect(root.bu.id).toBe('buRoot');
    const licensing = root.children.find((c) => c.bu.id === 'buLicensing')!;
    expect(licensing.children.map((c) => c.bu.id)).toEqual(['buNorth', 'buSouth']);
    expect(licensing.teams.map((t) => t.id)).toContain('teamLicensingManagers');
    const def = addBusinessUnit(bundledSample, 'East region', 'buLicensing');
    expect(def.org!.businessUnits!.at(-1)).toMatchObject({ id: 'buEastRegion', mode: 'owned', parentId: 'buLicensing' });
  });

  it('follows delegates while people are out of office', () => {
    // Sample: Layla is away until 2026-12-18 and delegates to Yousef.
    expect(isOutOfOffice(user(bundledSample, 'uLayla'), '2026-12-10')).toBe(true);
    expect(isOutOfOffice(user(bundledSample, 'uLayla'), '2026-12-19')).toBe(false);
    expect(resolveAssignee(bundledSample, 'uLayla', '2026-12-10')).toEqual({ userId: 'uYousef', chain: ['uLayla', 'uYousef'] });

    let def = setOutOfOffice(bundledSample, 'uYousef', { until: '2026-12-31', delegateUserId: 'uOmar' });
    expect(resolveAssignee(def, 'uLayla', '2026-12-10').userId).toBe('uOmar');

    def = setOutOfOffice(def, 'uOmar', { delegateUserId: 'uLayla' });
    expect(resolveAssignee(def, 'uLayla', '2026-12-10').userId).toBeNull();
    expect(validateOrg(def, '2026-12-10').some((i) => i.message.includes('team queue'))).toBe(true);

    def = setOutOfOffice(def, 'uOmar', null);
    expect(user(def, 'uOmar').outOfOffice).toBeUndefined();
  });

  it('suggests teammates first as delegates', () => {
    expect(delegateCandidates(bundledSample, 'uLayla').slice(0, 2).map((u) => u.id)).toEqual(['uOmar', 'uYousef']);
  });

  it('flags bad delegation and references', () => {
    let def = setOutOfOffice(bundledSample, 'uOmar', { from: '2026-12-20', until: '2026-12-01', delegateUserId: 'uOmar' });
    def = addTeam(def, { name: 'Ghosts', type: 'owner', memberUserIds: ['uNobody'] });
    const messages = validateOrg(def, '2026-12-10').map((i) => i.message);
    expect(messages).toContain('Out of office for "Omar Saleh" ends before it starts.');
    expect(messages).toContain('"Omar Saleh" cannot delegate to themselves.');
    expect(messages).toContain('Team "Ghosts" lists an unknown member uNobody.');
  });

  it('checks table permission scopes', () => {
    const applicant = bundledSample.org!.roles!.find((r) => r.id === 'applicant')!;
    for (const p of applicant.tablePermissions!) expect(permissionIssues(applicant, p)).toEqual([]);
    expect(permissionIssues(applicant, { table: 'annotation', scope: 'parent', privileges: ['read'] })).toEqual([
      'parent scope needs the relationship that links the table to the parent table.',
      'parent scope needs a parent permission.',
    ]);
    expect(permissionIssues(applicant, { table: 'x', scope: 'account', privileges: [] })).toHaveLength(2);
    expect(permissionIssues(applicant, { table: 'x', scope: 'global', privileges: ['write'] })[0]).toMatch(/every portal user/);
  });

  it('matches and binds directory objects', () => {
    const team = bundledSample.org!.teams!.find((t) => t.id === 'teamInspectors')!;
    const live = findDirectoryTeam(team, orgFixture)!;
    expect(live.id).toBe('t-i');
    const def = bindTeam(bundledSample, team.id, live);
    expect(def.org!.teams!.find((t) => t.id === team.id)).toMatchObject({ mode: 'bound', dataverseId: 't-i', hasQueue: true });
    expect(findDirectoryUser(user(bundledSample, 'uLayla'), orgFixture)?.openItems).toBe(6);
  });

  it('creates unique ids', () => {
    expect(newId('team', 'Field agents', ['teamFieldAgents'])).toBe('teamFieldAgents2');
    expect(newId('team', 'فريق', [])).toBe('team1');
  });
});
