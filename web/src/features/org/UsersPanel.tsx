import {
  Card,
  Dropdown,
  Input,
  mergeClasses,
  Option,
  Switch,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  Text,
} from '@fluentui/react-components';
import { useDefinition } from '@/state/DefinitionContext';
import type { OrgDirectory } from '../data/dataverseApi';
import { dateText, delegateCandidates, findDirectoryUser, isOutOfOffice, resolveAssignee, setOutOfOffice, teamsOf } from './orgModel';
import { useOrgStyles } from './shared';

const QUEUE = '__queue__';
const HIGH_LOAD = 5;

export function UsersPanel({ directory }: { directory?: OrgDirectory }) {
  const s = useOrgStyles();
  const { definition, update, lang } = useDefinition();
  const ar = lang === 'ar';
  const users = definition.org?.users ?? [];
  const nameOf = (id: string | null) => (id ? (users.find((u) => u.id === id)?.name ?? id) : ar ? 'قائمة انتظار الفريق' : 'Team queue');

  return (
    <Card className={s.card}>
      <Text as="h2" size={400} weight="semibold">
        {ar ? 'المستخدمون وعبء العمل والتفويض' : 'Users, workload and delegation'}
      </Text>
      <Table size="small" aria-label={ar ? 'المستخدمون' : 'Users'}>
        <TableHeader>
          <TableRow>
            <TableHeaderCell>{ar ? 'المستخدم' : 'User'}</TableHeaderCell>
            <TableHeaderCell>{ar ? 'الفريق' : 'Team'}</TableHeaderCell>
            <TableHeaderCell>{ar ? 'الحالات المفتوحة' : 'Open cases'}</TableHeaderCell>
            <TableHeaderCell>{ar ? 'خارج المكتب' : 'Out of office'}</TableHeaderCell>
            <TableHeaderCell>{ar ? 'التفويض إلى' : 'Delegate to'}</TableHeaderCell>
          </TableRow>
        </TableHeader>
        <TableBody>
          {users.map((u) => {
            const live = findDirectoryUser(u, directory);
            const ooo = u.outOfOffice;
            const off = !!ooo;
            const until = dateText(ooo?.until);
            const resolved = off && isOutOfOffice(u) ? resolveAssignee(definition, u.id) : undefined;
            return (
              <TableRow key={u.id}>
                <TableCell>
                  <Text weight="semibold" block>
                    {u.name}
                  </Text>
                  <Text size={200} className={s.muted}>
                    {u.title}
                    {directory && !live ? (ar ? ' · غير موجود في البيئة' : ' · not found in environment') : ''}
                  </Text>
                </TableCell>
                <TableCell>{teamsOf(definition, u.id).map((t) => t.name).join(', ') || '—'}</TableCell>
                <TableCell>
                  {live ? (
                    <span className={s.load} aria-label={`${live.openItems} ${ar ? 'حالات مفتوحة' : 'open cases'}`}>
                      <span className={mergeClasses(s.bar, live.openItems > HIGH_LOAD && s.barHigh)} style={{ width: `${Math.min(live.openItems, 10) * 8 + 2}px` }} />
                      {live.openItems}
                    </span>
                  ) : (
                    <span className={s.muted}>—</span>
                  )}
                </TableCell>
                <TableCell>
                  <div className={s.row}>
                    <Switch
                      aria-label={`${u.name} ${ar ? 'خارج المكتب' : 'out of office'}`}
                      checked={off}
                      label={off ? (until ? `${ar ? 'حتى' : 'until'} ${until}` : ar ? 'خارج المكتب' : 'Away') : ar ? 'متاح' : 'Available'}
                      onChange={(_, d) =>
                        update((def) =>
                          setOutOfOffice(def, u.id, d.checked ? { delegateUserId: delegateCandidates(def, u.id)[0]?.id } : null),
                        )
                      }
                    />
                    {off && (
                      <Input
                        type="date"
                        size="small"
                        aria-label={ar ? 'حتى تاريخ' : 'Until'}
                        value={until ?? ''}
                        onChange={(_, d) => update((def) => setOutOfOffice(def, u.id, { from: dateText(ooo?.from), until: d.value || undefined, delegateUserId: ooo?.delegateUserId }))}
                      />
                    )}
                  </div>
                </TableCell>
                <TableCell>
                  {off ? (
                    <>
                      <Dropdown
                        className={s.fill}
                        size="small"
                        aria-label={`${u.name} ${ar ? 'المفوض' : 'delegate'}`}
                        value={nameOf(ooo?.delegateUserId ?? null)}
                        selectedOptions={[ooo?.delegateUserId ?? QUEUE]}
                        onOptionSelect={(_, d) =>
                          update((def) =>
                            setOutOfOffice(def, u.id, {
                              from: dateText(ooo?.from),
                              until,
                              delegateUserId: d.optionValue === QUEUE ? undefined : d.optionValue,
                            }),
                          )
                        }
                      >
                        {delegateCandidates(definition, u.id).map((c) => (
                          <Option key={c.id} value={c.id}>
                            {c.name}
                          </Option>
                        ))}
                        <Option value={QUEUE}>{ar ? 'قائمة انتظار الفريق' : 'Team queue'}</Option>
                      </Dropdown>
                      {resolved && resolved.chain.length > 2 && (
                        <Text size={200} block className={s.warn}>
                          {ar ? 'يصل العمل إلى ' : 'Work reaches '}
                          {nameOf(resolved.userId)}
                        </Text>
                      )}
                    </>
                  ) : (
                    <span className={s.muted}>—</span>
                  )}
                </TableCell>
              </TableRow>
            );
          })}
        </TableBody>
      </Table>
      <Text size={200} className={s.muted}>
        {ar
          ? 'يتخطى الإسناد الموجودين خارج المكتب ويستخدم المفوض عنهم. جرّبه في المحاكاة.'
          : 'Assignment skips people who are out of office and uses their delegate. Try it in Simulate.'}
      </Text>
    </Card>
  );
}
