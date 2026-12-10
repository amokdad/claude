import { useState } from 'react';
import {
  Button,
  Card,
  Checkbox,
  Dropdown,
  Field,
  Input,
  Option,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  Text,
} from '@fluentui/react-components';
import { AddRegular, DeleteRegular, LinkRegular } from '@fluentui/react-icons';
import type { TeamType } from '@/generated/serviceDefinition';
import { useDefinition } from '@/state/DefinitionContext';
import type { OrgDirectory } from '../data/dataverseApi';
import { addTeam, bindTeam, findDirectoryTeam, removeTeam, updateTeam } from './orgModel';
import { ModeBadge, UserChip, useOrgStyles } from './shared';

const TYPES: Record<TeamType, { en: string; ar: string }> = {
  owner: { en: 'Owner team', ar: 'فريق مالك' },
  access: { en: 'Access team', ar: 'فريق وصول' },
  aadGroup: { en: 'Entra group team', ar: 'فريق مجموعة Entra' },
};

export function TeamsPanel({ directory }: { directory?: OrgDirectory }) {
  const s = useOrgStyles();
  const { definition, update, lang } = useDefinition();
  const ar = lang === 'ar';
  const org = definition.org ?? {};
  const users = org.users ?? [];
  const bus = org.businessUnits ?? [];
  const [draft, setDraft] = useState<{ name: string; type: TeamType; businessUnitId?: string; hasQueue: boolean }>({ name: '', type: 'owner', hasQueue: false });
  const nameTaken = (org.teams ?? []).some((t) => t.name.toLowerCase() === draft.name.trim().toLowerCase());

  return (
    <Card className={s.card}>
      <Text as="h2" size={400} weight="semibold">
        {ar ? 'الفرق وقوائم الانتظار' : 'Teams and queues'}
      </Text>
      <Table size="small" aria-label={ar ? 'الفرق' : 'Teams'}>
        <TableHeader>
          <TableRow>
            <TableHeaderCell>{ar ? 'الفريق' : 'Team'}</TableHeaderCell>
            <TableHeaderCell>{ar ? 'النوع' : 'Type'}</TableHeaderCell>
            <TableHeaderCell>{ar ? 'وحدة العمل' : 'Business unit'}</TableHeaderCell>
            <TableHeaderCell>{ar ? 'الأعضاء' : 'Members'}</TableHeaderCell>
            <TableHeaderCell>{ar ? 'الحالة' : 'Status'}</TableHeaderCell>
            <TableHeaderCell />
          </TableRow>
        </TableHeader>
        <TableBody>
          {(org.teams ?? []).map((team) => {
            const live = findDirectoryTeam(team, directory);
            const members = users.filter((u) => team.memberUserIds?.includes(u.id));
            return (
              <TableRow key={team.id}>
                <TableCell>
                  <Text weight="semibold">{team.name}</Text>
                </TableCell>
                <TableCell>
                  {ar ? TYPES[team.type].ar : TYPES[team.type].en}
                  {team.hasQueue ? (ar ? ' + قائمة انتظار' : ' + queue') : ''}
                </TableCell>
                <TableCell>{bus.find((b) => b.id === team.businessUnitId)?.name ?? '—'}</TableCell>
                <TableCell>
                  {team.mode === 'bound' ? (
                    <div className={s.avatars}>
                      {members.map((u) => (
                        <UserChip key={u.id} user={u} lang={lang} />
                      ))}
                    </div>
                  ) : (
                    <Dropdown
                      className={s.fill}
                      size="small"
                      multiselect
                      aria-label={`${team.name} ${ar ? 'الأعضاء' : 'members'}`}
                      value={members.map((u) => u.name).join(', ')}
                      selectedOptions={team.memberUserIds ?? []}
                      onOptionSelect={(_, d) => update((def) => updateTeam(def, team.id, (t) => ({ ...t, memberUserIds: d.selectedOptions })))}
                    >
                      {users.map((u) => (
                        <Option key={u.id} value={u.id}>
                          {u.name}
                        </Option>
                      ))}
                    </Dropdown>
                  )}
                </TableCell>
                <TableCell>
                  <ModeBadge mode={team.mode} lang={lang} missing={team.mode === 'bound' && !!directory && !live} />
                </TableCell>
                <TableCell>
                  <div className={s.row}>
                    {team.mode !== 'bound' && live && (
                      <Button size="small" appearance="subtle" icon={<LinkRegular />} onClick={() => update((d) => bindTeam(d, team.id, live))}>
                        {ar ? 'ربط بالموجود' : 'Bind to existing'}
                      </Button>
                    )}
                    {team.mode !== 'bound' && (
                      <Button size="small" appearance="subtle" icon={<DeleteRegular />} aria-label={`${ar ? 'حذف' : 'Remove'} ${team.name}`} onClick={() => update((d) => removeTeam(d, team.id))} />
                    )}
                  </div>
                </TableCell>
              </TableRow>
            );
          })}
        </TableBody>
      </Table>
      <Text size={200} className={s.muted}>
        {ar ? 'عضوية الفرق المرتبطة تدار في Dataverse.' : 'Membership of bound teams stays managed in Dataverse.'}
      </Text>

      <div className={s.form}>
        <Field label={ar ? 'فريق جديد' : 'New team'} validationMessage={nameTaken ? (ar ? 'الاسم مستخدم' : 'Name already used') : undefined} validationState={nameTaken ? 'error' : 'none'}>
          <Input size="small" value={draft.name} onChange={(_, d) => setDraft({ ...draft, name: d.value })} placeholder={ar ? 'الاسم' : 'Name'} />
        </Field>
        <Field label={ar ? 'النوع' : 'Type'}>
          <Dropdown size="small" value={ar ? TYPES[draft.type].ar : TYPES[draft.type].en} selectedOptions={[draft.type]} onOptionSelect={(_, d) => setDraft({ ...draft, type: d.optionValue as TeamType })}>
            {(Object.keys(TYPES) as TeamType[]).map((k) => (
              <Option key={k} value={k}>
                {ar ? TYPES[k].ar : TYPES[k].en}
              </Option>
            ))}
          </Dropdown>
        </Field>
        <Field label={ar ? 'وحدة العمل' : 'Business unit'}>
          <Dropdown
            size="small"
            value={bus.find((b) => b.id === draft.businessUnitId)?.name ?? ''}
            selectedOptions={draft.businessUnitId ? [draft.businessUnitId] : []}
            onOptionSelect={(_, d) => setDraft({ ...draft, businessUnitId: d.optionValue })}
          >
            {bus.map((b) => (
              <Option key={b.id} value={b.id}>
                {b.name}
              </Option>
            ))}
          </Dropdown>
        </Field>
        <Checkbox label={ar ? 'مع قائمة انتظار' : 'With queue'} checked={draft.hasQueue} onChange={(_, d) => setDraft({ ...draft, hasQueue: !!d.checked })} />
        <Button
          size="small"
          icon={<AddRegular />}
          disabled={!draft.name.trim() || nameTaken}
          onClick={() => {
            update((d) =>
              addTeam(d, {
                name: draft.name.trim(),
                type: draft.type,
                hasQueue: draft.hasQueue || undefined,
                businessUnitId: draft.businessUnitId,
                memberUserIds: [],
              }),
            );
            setDraft({ name: '', type: 'owner', hasQueue: false });
          }}
        >
          {ar ? 'إضافة فريق' : 'Add team'}
        </Button>
      </div>
    </Card>
  );
}
