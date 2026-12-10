import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  Badge,
  Button,
  Card,
  Field,
  Input,
  makeStyles,
  MessageBar,
  MessageBarBody,
  Radio,
  RadioGroup,
  Select,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  Text,
  tokens,
} from '@fluentui/react-components';
import type { InFlightPolicy } from '@/generated/serviceDefinition';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { t, type Lang } from '@/shared/i18n';
import { versionsApi, type AuditEntry, type DefinitionChange, type VersionInfo, type VersionStatus } from './versionsApi';
import { ACTION_LABEL, IN_FLIGHT, STATUS_COLOR, STATUS_LABEL, compareVersions, describeChange, groupChanges } from './versionLogic';

const useStyles = makeStyles({
  grid: { display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(420px, 1fr))', gap: tokens.spacingHorizontalL, marginBlockStart: tokens.spacingVerticalL },
  card: { padding: tokens.spacingHorizontalL, display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS },
  actions: { display: 'flex', gap: tokens.spacingHorizontalXS, flexWrap: 'wrap' },
  row: { display: 'flex', gap: tokens.spacingHorizontalM, alignItems: 'end', flexWrap: 'wrap' },
  muted: { color: tokens.colorNeutralForeground3 },
  diff: { fontFamily: tokens.fontFamilyMonospace, fontSize: tokens.fontSizeBase200, margin: 0, paddingInlineStart: tokens.spacingHorizontalM },
});

const L = (lang: Lang, en: string, ar: string) => (lang === 'ar' ? ar : en);

function fmt(date: string | undefined, lang: Lang) {
  if (!date) return '—';
  return new Date(date).toLocaleString(lang === 'ar' ? 'ar-AE' : 'en-GB', { dateStyle: 'medium', timeStyle: 'short' });
}

/** Version history, lifecycle actions, in-flight policy, diff between versions and audit trail. */
export function VersionsPage() {
  const s = useStyles();
  const { definition, lang, update } = useDefinition();
  const key = definition.metadata.id;
  const [versions, setVersions] = useState<VersionInfo[]>();
  const [audit, setAudit] = useState<AuditEntry[]>([]);
  const [offline, setOffline] = useState(false);
  const [message, setMessage] = useState<{ intent: 'success' | 'error'; text: string }>();
  const [busy, setBusy] = useState(false);
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [diff, setDiff] = useState<DefinitionChange[]>();

  const load = useCallback(async () => {
    try {
      const [v, a] = await Promise.all([versionsApi.list(key), versionsApi.audit(key)]);
      v.sort((x, y) => compareVersions(y.version, x.version));
      setVersions(v);
      setAudit(a);
      setOffline(false);
      if (v.length >= 2) {
        setTo((cur) => cur || v[0].version);
        setFrom((cur) => cur || v[1].version);
      }
    } catch {
      setOffline(true);
    }
  }, [key]);

  useEffect(() => {
    void load();
  }, [load]);

  const run = async (fn: () => Promise<unknown>, ok: string) => {
    setBusy(true);
    try {
      await fn();
      setMessage({ intent: 'success', text: ok });
      await load();
    } catch (e) {
      const details = (e as { details?: { message?: string }[] }).details;
      const extra = Array.isArray(details) ? ` ${details.map((d) => d.message).filter(Boolean).join(' ')}` : '';
      setMessage({ intent: 'error', text: `${(e as Error).message}${extra}` });
    } finally {
      setBusy(false);
    }
  };

  const compare = () => run(async () => setDiff(await versionsApi.diff(key, from, to)), L(lang, `Compared ${from} → ${to}`, `تمت المقارنة ${from} ← ${to}`));

  const policy: InFlightPolicy = definition.versioning.inFlightPolicy ?? 'finishOnOriginal';
  const setPolicy = (p: InFlightPolicy) => update((d) => ({ ...d, versioning: { ...d.versioning, inFlightPolicy: p } }));
  const stepOptions = useMemo(() => definition.journey.steps.map((st) => ({ id: st.id, name: t(st.name, lang) })), [definition, lang]);
  const mapping = definition.versioning.stepMapping ?? [];
  const setMapping = (fromStepId: string, toStepId: string) =>
    update((d) => {
      const rest = (d.versioning.stepMapping ?? []).filter((m) => m.fromStepId !== fromStepId);
      return { ...d, versioning: { ...d.versioning, stepMapping: toStepId ? [...rest, { fromStepId, toStepId }] : rest } };
    });

  const rows: VersionInfo[] =
    versions ??
    [
      {
        version: definition.versioning.version,
        status: (definition.versioning.status.charAt(0).toUpperCase() + definition.versioning.status.slice(1)) as VersionStatus,
        editable: true,
        isCurrent: false,
        nextStatuses: [],
        liveIn: [],
        createdAt: '',
        updatedAt: '',
        summary: definition.versioning.changeLog?.find((c) => c.version === definition.versioning.version)?.summary,
      },
    ];

  return (
    <>
      <PageHeader
        title={L(lang, 'Versions', 'الإصدارات')}
        subtitle={L(lang, 'Every publish creates an immutable version. Cases keep running on the version they started on.', 'كل نشر ينشئ إصداراً ثابتاً، وتستمر الطلبات على الإصدار الذي بدأت به.')}
      />
      {offline && (
        <MessageBar intent="warning">
          <MessageBarBody>{L(lang, 'API not reachable: showing the version in the editor only.', 'تعذر الوصول إلى الخادم: يتم عرض الإصدار الحالي فقط.')}</MessageBarBody>
        </MessageBar>
      )}
      {message && (
        <MessageBar intent={message.intent}>
          <MessageBarBody>{message.text}</MessageBarBody>
        </MessageBar>
      )}

      <div className={s.grid}>
        <Card className={s.card}>
          <Text as="h2" weight="semibold" size={400}>
            {L(lang, 'Versions', 'الإصدارات')}
          </Text>
          <Table size="small" aria-label={L(lang, 'Versions', 'الإصدارات')}>
            <TableHeader>
              <TableRow>
                <TableHeaderCell>{L(lang, 'Version', 'الإصدار')}</TableHeaderCell>
                <TableHeaderCell>{L(lang, 'Status', 'الحالة')}</TableHeaderCell>
                <TableHeaderCell>{L(lang, 'Live in', 'منشور في')}</TableHeaderCell>
                <TableHeaderCell>{L(lang, 'Published', 'تاريخ النشر')}</TableHeaderCell>
                <TableHeaderCell>{L(lang, 'Actions', 'الإجراءات')}</TableHeaderCell>
              </TableRow>
            </TableHeader>
            <TableBody>
              {rows.map((v) => (
                <TableRow key={v.version}>
                  <TableCell>
                    <Text weight="semibold">v{v.version}</Text>
                    {v.summary && (
                      <div className={s.muted}>
                        <Text size={200}>{v.summary}</Text>
                      </div>
                    )}
                  </TableCell>
                  <TableCell>
                    <Badge appearance="tint" color={STATUS_COLOR[v.status] ?? 'informative'}>
                      {STATUS_LABEL[v.status]?.[lang] ?? v.status}
                    </Badge>{' '}
                    {v.isCurrent && <Badge appearance="outline">{L(lang, 'current', 'الحالي')}</Badge>}
                  </TableCell>
                  <TableCell>{v.liveIn.length ? v.liveIn.join(', ') : '—'}</TableCell>
                  <TableCell>{v.publishedAt ? fmt(v.publishedAt, lang) : v.editable ? L(lang, 'editing', 'قيد التعديل') : '—'}</TableCell>
                  <TableCell>
                    <div className={s.actions}>
                      {v.nextStatuses.map((next) => (
                        <Button
                          key={next}
                          size="small"
                          appearance={next === 'Published' || next === 'Approved' ? 'primary' : 'secondary'}
                          disabled={busy}
                          onClick={() => run(() => versionsApi.setStatus(key, v.version, next), `v${v.version}: ${STATUS_LABEL[next][lang]}`)}
                        >
                          {ACTION_LABEL[next][lang]}
                        </Button>
                      ))}
                      {versions && (
                        <Button size="small" disabled={busy} onClick={() => run(() => versionsApi.newDraft(key, v.version), L(lang, `New draft from v${v.version}`, `مسودة جديدة من v${v.version}`))}>
                          {L(lang, 'New draft', 'مسودة جديدة')}
                        </Button>
                      )}
                    </div>
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </Card>

        <Card className={s.card}>
          <Text as="h2" weight="semibold" size={400}>
            {L(lang, `When v${definition.versioning.version} is deployed, in-flight cases…`, `عند نشر v${definition.versioning.version}، الطلبات الجارية…`)}
          </Text>
          <RadioGroup value={policy} onChange={(_, d) => setPolicy(d.value as InFlightPolicy)}>
            {(Object.keys(IN_FLIGHT) as InFlightPolicy[]).map((p) => (
              <Radio
                key={p}
                value={p}
                label={
                  <span>
                    <Text weight="semibold">{IN_FLIGHT[p].title[lang]}</Text>
                    <br />
                    <Text size={200} className={s.muted}>
                      {IN_FLIGHT[p].body[lang]}
                    </Text>
                  </span>
                }
              />
            ))}
          </RadioGroup>
          {policy !== 'finishOnOriginal' && (
            <>
              <Text weight="semibold">{L(lang, 'Step mapping', 'ربط الخطوات')}</Text>
              <Text size={200} className={s.muted}>
                {L(lang, 'Where cases sitting in a removed step of the previous version continue. Type the old step id and press Enter.', 'أين تستمر الطلبات الموجودة في خطوة محذوفة من الإصدار السابق. اكتب معرف الخطوة واضغط Enter.')}
              </Text>
              <Table size="small" aria-label={L(lang, 'Step mapping', 'ربط الخطوات')}>
                <TableHeader>
                  <TableRow>
                    <TableHeaderCell>{L(lang, 'From step', 'من الخطوة')}</TableHeaderCell>
                    <TableHeaderCell>{L(lang, 'To step', 'إلى الخطوة')}</TableHeaderCell>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {[...mapping, { fromStepId: '', toStepId: '' }].map((m, i) => (
                    <TableRow key={m.fromStepId || `new-${i}`}>
                      <TableCell>
                        {m.fromStepId || (
                          <Input
                            aria-label={L(lang, 'Step id in the previous version', 'معرف الخطوة في الإصدار السابق')}
                            placeholder={L(lang, 'Step id in the previous version', 'معرف الخطوة في الإصدار السابق')}
                            onKeyDown={(e) => {
                              const value = (e.target as HTMLInputElement).value.trim();
                              if (e.key === 'Enter' && value) setMapping(value, stepOptions[0]?.id ?? '');
                            }}
                          />
                        )}
                      </TableCell>
                      <TableCell>
                        {m.fromStepId && (
                          <Select aria-label={L(lang, 'To step', 'إلى الخطوة')} value={m.toStepId} onChange={(_, d) => setMapping(m.fromStepId, d.value)}>
                            <option value="">{L(lang, '(remove)', '(حذف)')}</option>
                            {stepOptions.map((o) => (
                              <option key={o.id} value={o.id}>
                                {o.name}
                              </option>
                            ))}
                          </Select>
                        )}
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            </>
          )}
        </Card>

        <Card className={s.card}>
          <Text as="h2" weight="semibold" size={400}>
            {L(lang, 'Compare versions', 'مقارنة الإصدارات')}
          </Text>
          <div className={s.row}>
            <Field label={L(lang, 'From', 'من')}>
              <Select value={from} onChange={(_, d) => setFrom(d.value)} disabled={!versions}>
                <option value="" />
                {(versions ?? []).map((v) => (
                  <option key={v.version}>{v.version}</option>
                ))}
              </Select>
            </Field>
            <Field label={L(lang, 'To', 'إلى')}>
              <Select value={to} onChange={(_, d) => setTo(d.value)} disabled={!versions}>
                <option value="" />
                {(versions ?? []).map((v) => (
                  <option key={v.version}>{v.version}</option>
                ))}
              </Select>
            </Field>
            <Button onClick={compare} disabled={!from || !to || from === to || busy}>
              {L(lang, 'Compare', 'قارن')}
            </Button>
          </div>
          {diff &&
            (diff.length === 0 ? (
              <Text className={s.muted}>{L(lang, 'No differences.', 'لا توجد فروقات.')}</Text>
            ) : (
              groupChanges(diff).map(([area, items]) => (
                <div key={area}>
                  <Text weight="semibold">{area}</Text>
                  <ul className={s.diff}>
                    {items.map((c) => (
                      <li key={`${c.area}:${c.id}`} dir="auto">
                        {describeChange(c)}
                      </li>
                    ))}
                  </ul>
                </div>
              ))
            ))}
        </Card>

        <Card className={s.card}>
          <Text as="h2" weight="semibold" size={400}>
            {L(lang, 'Audit trail', 'سجل التدقيق')}
          </Text>
          {audit.length === 0 ? (
            <Text className={s.muted}>{L(lang, 'No activity recorded yet.', 'لا يوجد نشاط مسجل بعد.')}</Text>
          ) : (
            <Table size="small" aria-label={L(lang, 'Audit trail', 'سجل التدقيق')}>
              <TableHeader>
                <TableRow>
                  <TableHeaderCell>{L(lang, 'When', 'متى')}</TableHeaderCell>
                  <TableHeaderCell>{L(lang, 'Who', 'من')}</TableHeaderCell>
                  <TableHeaderCell>{L(lang, 'What', 'ماذا')}</TableHeaderCell>
                  <TableHeaderCell>{L(lang, 'Version', 'الإصدار')}</TableHeaderCell>
                </TableRow>
              </TableHeader>
              <TableBody>
                {audit.map((a, i) => (
                  <TableRow key={i}>
                    <TableCell>{fmt(a.at, lang)}</TableCell>
                    <TableCell>{a.actor}</TableCell>
                    <TableCell>
                      {a.action}
                      {a.details ? ` · ${a.details}` : ''}
                    </TableCell>
                    <TableCell>{a.version ? <Badge appearance="outline">v{a.version}</Badge> : '—'}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          )}
        </Card>
      </div>
    </>
  );
}
