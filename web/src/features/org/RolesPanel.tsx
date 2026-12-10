import { useState } from 'react';
import {
  Button,
  Card,
  Combobox,
  Dropdown,
  Input,
  Option,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  Text,
  ToggleButton,
} from '@fluentui/react-components';
import { AddRegular, DeleteRegular } from '@fluentui/react-icons';
import type { PermissionScope, Privilege, Role, TablePermission } from '@/generated/serviceDefinition';
import { useDefinition } from '@/state/DefinitionContext';
import { t } from '@/shared/i18n';
import type { Catalog, OrgDirectory } from '../data/dataverseApi';
import { permissionIssues, setPermission, updateRole } from './orgModel';
import { ModeBadge, useOrgStyles } from './shared';

const SCOPES: { id: PermissionScope; en: string; ar: string }[] = [
  { id: 'global', en: 'Global', ar: 'عام' },
  { id: 'contact', en: 'Contact', ar: 'جهة الاتصال' },
  { id: 'account', en: 'Account', ar: 'الحساب' },
  { id: 'self', en: 'Self', ar: 'ذاتي' },
  { id: 'parent', en: 'Parent', ar: 'الأب' },
];
const PRIVILEGES: Privilege[] = ['read', 'write', 'create', 'delete', 'append', 'appendTo'];

const union = (...lists: (string[] | undefined)[]) => [...new Set(lists.flatMap((l) => l ?? []))].sort((a, b) => a.localeCompare(b));

/** Multiselect over known names plus a field to add a new (owned, created on deploy) name. */
function NamePicker({ label, known, value, onChange }: { label: string; known: string[]; value: string[]; onChange: (v: string[]) => void }) {
  const s = useOrgStyles();
  const [text, setText] = useState('');
  const options = union(known, value);
  return (
    <Combobox
      className={s.fill}
      size="small"
      multiselect
      freeform
      aria-label={label}
      placeholder={value.join(', ') || '—'}
      value={text}
      selectedOptions={value}
      onChange={(e) => setText(e.target.value)}
      onOptionSelect={(_, d) => {
        setText('');
        onChange(d.selectedOptions);
      }}
      onKeyDown={(e) => {
        if (e.key === 'Enter' && text.trim() && !options.includes(text.trim())) {
          onChange([...value, text.trim()]);
          setText('');
        }
      }}
    >
      {options.map((n) => (
        <Option key={n} value={n}>
          {known.includes(n) ? n : `${n} (new)`}
        </Option>
      ))}
    </Combobox>
  );
}

function PermissionEditor({ role, catalog }: { role: Role; catalog?: Catalog }) {
  const s = useOrgStyles();
  const { definition, update, lang } = useDefinition();
  const ar = lang === 'ar';
  const tables = union((definition.data?.tables ?? []).map((x) => x.logicalName), catalog?.tables.map((x) => x.logicalName));
  const relationshipsOf = (table: string) =>
    union(
      definition.data?.tables?.find((x) => x.logicalName === table)?.relationships?.map((r) => r.name),
      catalog?.tables.find((x) => x.logicalName === table)?.relationships.map((r) => r.schemaName),
    );
  const perms = role.tablePermissions ?? [];
  const set = (i: number, p: TablePermission | null) => update((d) => setPermission(d, role.id, i, p));

  return (
    <Card className={s.card} aria-label={`${t(role.name, lang)} ${ar ? 'أذونات الجداول' : 'table permissions'}`}>
      <Text as="h3" weight="semibold">
        {ar ? 'أذونات الجداول' : 'Table permissions'} · {t(role.name, lang)}
      </Text>
      <Text size={200} className={s.muted}>
        {ar
          ? 'تتحكم أذونات الجداول بما يراه مستخدمو البوابة. النطاق: عام، جهة الاتصال، الحساب، ذاتي، أو عبر إذن أب.'
          : "Power Pages table permissions control what portal users can see. Scope: global, the user's contact or account, self, or through a parent permission."}
      </Text>
      <Table size="small">
        <TableHeader>
          <TableRow>
            <TableHeaderCell>{ar ? 'الاسم' : 'Name'}</TableHeaderCell>
            <TableHeaderCell>{ar ? 'الجدول' : 'Table'}</TableHeaderCell>
            <TableHeaderCell>{ar ? 'النطاق' : 'Scope'}</TableHeaderCell>
            <TableHeaderCell>{ar ? 'العلاقة / الأب' : 'Relationship / parent'}</TableHeaderCell>
            <TableHeaderCell>{ar ? 'الصلاحيات' : 'Privileges'}</TableHeaderCell>
            <TableHeaderCell />
          </TableRow>
        </TableHeader>
        <TableBody>
          {perms.map((p, i) => {
            const problems = permissionIssues(role, p);
            const needsRel = p.scope === 'contact' || p.scope === 'account' || p.scope === 'parent';
            return (
              <TableRow key={i}>
                <TableCell>
                  <Input className={s.fill} size="small" aria-label={ar ? 'الاسم' : 'Name'} value={p.name ?? ''} onChange={(_, d) => set(i, { ...p, name: d.value || undefined })} />
                  {problems.map((m) => (
                    <Text key={m} size={200} block className={s.warn}>
                      {m}
                    </Text>
                  ))}
                </TableCell>
                <TableCell>
                  <Dropdown className={s.fill} size="small" aria-label={ar ? 'الجدول' : 'Table'} value={p.table} selectedOptions={[p.table]} onOptionSelect={(_, d) => set(i, { ...p, table: d.optionValue ?? p.table, relationship: undefined })}>
                    {tables.map((x) => (
                      <Option key={x} value={x}>
                        {x}
                      </Option>
                    ))}
                  </Dropdown>
                </TableCell>
                <TableCell>
                  <Dropdown
                    className={s.fill}
                    size="small"
                    aria-label={ar ? 'النطاق' : 'Scope'}
                    value={SCOPES.find((x) => x.id === p.scope)?.[ar ? 'ar' : 'en'] ?? p.scope}
                    selectedOptions={[p.scope]}
                    onOptionSelect={(_, d) => {
                      const scope = d.optionValue as PermissionScope;
                      set(i, { ...p, scope, ...(scope === 'parent' ? {} : { parentPermission: undefined }), ...(scope === 'global' || scope === 'self' ? { relationship: undefined } : {}) });
                    }}
                  >
                    {SCOPES.map((x) => (
                      <Option key={x.id} value={x.id}>
                        {ar ? x.ar : x.en}
                      </Option>
                    ))}
                  </Dropdown>
                </TableCell>
                <TableCell>
                  {needsRel && (
                    <Combobox
                      className={s.fill}
                      size="small"
                      freeform
                      aria-label={ar ? 'العلاقة' : 'Relationship'}
                      value={p.relationship ?? ''}
                      selectedOptions={p.relationship ? [p.relationship] : []}
                      onChange={(e) => set(i, { ...p, relationship: e.target.value || undefined })}
                      onOptionSelect={(_, d) => set(i, { ...p, relationship: d.optionValue })}
                    >
                      {relationshipsOf(p.table).map((r) => (
                        <Option key={r} value={r}>
                          {r}
                        </Option>
                      ))}
                    </Combobox>
                  )}
                  {p.scope === 'parent' && (
                    <Dropdown
                      className={s.fill}
                      size="small"
                      aria-label={ar ? 'الإذن الأب' : 'Parent permission'}
                      value={p.parentPermission ?? ''}
                      selectedOptions={p.parentPermission ? [p.parentPermission] : []}
                      onOptionSelect={(_, d) => set(i, { ...p, parentPermission: d.optionValue })}
                    >
                      {perms.filter((x) => x !== p && x.name).map((x) => (
                        <Option key={x.name} value={x.name!}>
                          {x.name!}
                        </Option>
                      ))}
                    </Dropdown>
                  )}
                </TableCell>
                <TableCell>
                  <div className={s.row}>
                    {PRIVILEGES.map((pv) => (
                      <ToggleButton
                        key={pv}
                        size="small"
                        shape="circular"
                        checked={p.privileges.includes(pv)}
                        onClick={() => set(i, { ...p, privileges: p.privileges.includes(pv) ? p.privileges.filter((x) => x !== pv) : [...p.privileges, pv] })}
                      >
                        {pv}
                      </ToggleButton>
                    ))}
                  </div>
                </TableCell>
                <TableCell>
                  <Button size="small" appearance="subtle" icon={<DeleteRegular />} aria-label={ar ? 'حذف' : 'Remove permission'} onClick={() => set(i, null)} />
                </TableCell>
              </TableRow>
            );
          })}
        </TableBody>
      </Table>
      <div>
        <Button
          size="small"
          icon={<AddRegular />}
          disabled={tables.length === 0}
          onClick={() => set(perms.length, { name: `${t(role.name, 'en')} ${perms.length + 1}`, table: definition.data?.tables?.find((x) => x.isCaseTable)?.logicalName ?? tables[0], scope: 'contact', privileges: ['read'] })}
        >
          {ar ? 'إضافة إذن' : 'Add permission'}
        </Button>
      </div>
    </Card>
  );
}

export function RolesPanel({ directory, catalog }: { directory?: OrgDirectory; catalog?: Catalog }) {
  const s = useOrgStyles();
  const { definition, update, lang } = useDefinition();
  const ar = lang === 'ar';
  const roles = definition.org?.roles ?? [];
  const [selected, setSelected] = useState<string | undefined>(roles.find((r) => r.audience === 'external')?.id ?? roles[0]?.id);
  const role = roles.find((r) => r.id === selected);
  const securityNames = directory?.securityRoles.map((r) => r.name) ?? [];
  const webNames = directory?.webRoles.map((r) => r.name) ?? [];
  const missing = (r: Role) =>
    r.mode === 'bound' &&
    !!directory &&
    ((r.dataverseSecurityRoles ?? []).some((n) => !securityNames.some((x) => x.toLowerCase() === n.toLowerCase())) ||
      (r.webRoles ?? []).some((n) => !webNames.some((x) => x.toLowerCase() === n.toLowerCase())));

  return (
    <>
      <Card className={s.card}>
        <Text as="h2" size={400} weight="semibold">
          {ar ? 'الأدوار' : 'Roles'}
        </Text>
        <Text size={200}>
          {ar
            ? 'يرتبط دور المصمم بدور أمان في Dataverse لمستخدمي المكتب الخلفي ودور ويب في Power Pages لمستخدمي البوابة.'
            : 'A designer role maps to a Dataverse security role for back-office users and a Power Pages web role for portal users.'}
        </Text>
        <Table size="small" aria-label={ar ? 'الأدوار' : 'Roles'}>
          <TableHeader>
            <TableRow>
              <TableHeaderCell>{ar ? 'دور المصمم' : 'Designer role'}</TableHeaderCell>
              <TableHeaderCell>{ar ? 'دور الأمان في Dataverse' : 'Dataverse security role'}</TableHeaderCell>
              <TableHeaderCell>{ar ? 'دور الويب في Power Pages' : 'Power Pages web role'}</TableHeaderCell>
              <TableHeaderCell>{ar ? 'أذونات الجداول' : 'Table permissions'}</TableHeaderCell>
              <TableHeaderCell>{ar ? 'الحالة' : 'Status'}</TableHeaderCell>
            </TableRow>
          </TableHeader>
          <TableBody>
            {roles.map((r) => (
              <TableRow key={r.id} aria-selected={r.id === selected}>
                <TableCell>
                  <Button appearance={r.id === selected ? 'primary' : 'transparent'} size="small" onClick={() => setSelected(r.id)}>
                    {t(r.name, lang)}
                  </Button>
                  <Text size={200}> {r.audience === 'external' ? (ar ? 'بوابة' : 'portal') : ar ? 'داخلي' : 'internal'}</Text>
                </TableCell>
                <TableCell>
                  <NamePicker
                    label={`${t(r.name, lang)} security roles`}
                    known={securityNames}
                    value={r.dataverseSecurityRoles ?? []}
                    onChange={(v) => update((d) => updateRole(d, r.id, (x) => ({ ...x, dataverseSecurityRoles: v })))}
                  />
                </TableCell>
                <TableCell>
                  <NamePicker label={`${t(r.name, lang)} web roles`} known={webNames} value={r.webRoles ?? []} onChange={(v) => update((d) => updateRole(d, r.id, (x) => ({ ...x, webRoles: v })))} />
                </TableCell>
                <TableCell>{r.tablePermissions?.length ?? 0}</TableCell>
                <TableCell>
                  <ModeBadge mode={r.mode} lang={lang} missing={missing(r)} />
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </Card>
      {role && <PermissionEditor role={role} catalog={catalog} />}
    </>
  );
}
