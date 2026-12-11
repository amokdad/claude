import { useCallback, useEffect, useRef, useState } from 'react';
import {
  Badge,
  Button,
  Card,
  Checkbox,
  Field,
  Link,
  makeStyles,
  MessageBar,
  MessageBarBody,
  ProgressBar,
  Select,
  Text,
  tokens,
} from '@fluentui/react-components';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { EmptyState } from '@/shared/States';
import { ClipboardTaskListLtrRegular, CloudArrowUpRegular, HistoryRegular } from '@fluentui/react-icons';
import type { Lang } from '@/shared/i18n';
import { api } from '@/api/client';
import { versionsApi, type VersionInfo } from '@/features/versions/versionsApi';
import { ChosenSite } from '@/features/settings/ChosenSite';
import { deployApi, type DeployJob, type Environment, type PlanResponse } from './deployApi';
import { TARGET_LABEL, canDeploy, describeChange, groupByTarget, kindCounts, visibleChanges } from './planView';

const useStyles = makeStyles({
  stack: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalM, marginBlockStart: tokens.spacingVerticalL },
  card: { padding: tokens.spacingHorizontalL, display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS },
  row: { display: 'flex', gap: tokens.spacingHorizontalM, alignItems: 'end', flexWrap: 'wrap', '& > h2': { alignSelf: 'center' }, '& > .fui-Badge': { alignSelf: 'center' } },
  cardTitle: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, margin: 0 },
  sum: { display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(120px, 1fr))', gap: tokens.spacingHorizontalS },
  tile: {
    display: 'flex',
    flexDirection: 'column',
    gap: '2px',
    paddingBlock: tokens.spacingVerticalM,
    paddingInline: tokens.spacingHorizontalL,
    borderRadius: tokens.borderRadiusLarge,
    background: tokens.colorNeutralBackground2,
    color: tokens.colorNeutralForeground3,
    fontSize: tokens.fontSizeBase200,
  },
  num: { fontSize: tokens.fontSizeHero700, lineHeight: tokens.lineHeightHero700, fontWeight: tokens.fontWeightSemibold, display: 'block', color: tokens.colorNeutralForeground1, fontVariantNumeric: 'tabular-nums' },
  group: {
    borderRadius: tokens.borderRadiusMedium,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    '& > summary': { cursor: 'pointer', paddingBlock: tokens.spacingVerticalS, paddingInline: tokens.spacingHorizontalM },
    '& > summary:hover': { background: tokens.colorNeutralBackground1Hover },
    '& > ul': { paddingBlockEnd: tokens.spacingVerticalS, paddingInlineStart: tokens.spacingHorizontalXXL },
  },
  ok: { color: tokens.colorPaletteGreenForeground1 },
  warn: { color: tokens.colorPaletteMarigoldForeground1 },
  bad: { color: tokens.colorPaletteRedForeground1 },
  muted: { color: tokens.colorNeutralForeground3 },
  list: { fontFamily: tokens.fontFamilyMonospace, fontSize: tokens.fontSizeBase200, margin: 0, paddingInlineStart: tokens.spacingHorizontalM },
  log: {
    fontFamily: tokens.fontFamilyMonospace,
    fontSize: tokens.fontSizeBase200,
    lineHeight: tokens.lineHeightBase300,
    backgroundColor: '#101218',
    color: '#D6DAE4',
    borderRadius: tokens.borderRadiusLarge,
    padding: tokens.spacingHorizontalL,
    maxBlockSize: '320px',
    overflowY: 'auto',
    margin: 0,
    listStyle: 'none',
    '& li': { display: 'flex', gap: tokens.spacingHorizontalM },
  },
  time: { color: '#7D8597', flexShrink: 0 },
  logOk: { color: '#6CCB5F' },
  logWarn: { color: '#F2C661' },
  logBad: { color: '#FF8A8A' },
});

const L = (lang: Lang, en: string, ar: string) => (lang === 'ar' ? ar : en);

/** Validate, plan (diff against the environment, incl. drift), deploy with a live log, and export the solution. */
export function DeployPage() {
  const s = useStyles();
  const { definition, lang } = useDefinition();
  const key = definition.metadata.id;
  const [envs, setEnvs] = useState<Environment[]>([]);
  const [versions, setVersions] = useState<VersionInfo[]>([]);
  const [env, setEnv] = useState('dev');
  const [version, setVersion] = useState(definition.versioning.version);
  const [offline, setOffline] = useState(false);
  const [validation, setValidation] = useState<string>();
  const [plan, setPlan] = useState<PlanResponse>();
  const [ack, setAck] = useState(false);
  const [destructive, setDestructive] = useState(false);
  const [job, setJob] = useState<DeployJob>();
  const [history, setHistory] = useState<DeployJob[]>([]);
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState<'plan' | 'deploy'>();
  const timer = useRef<ReturnType<typeof setTimeout>>(undefined);

  const loadHistory = useCallback(() => {
    deployApi.jobs(key).then(setHistory).catch(() => undefined);
  }, [key]);

  useEffect(() => {
    Promise.all([deployApi.environments(), versionsApi.list(key)])
      .then(([e, v]) => {
        setEnvs(e);
        // Default to a real Dataverse environment when one is connected, never silently to a simulation.
        const real = e.find((x) => x.kind === 'dataverse' && !x.isProtected) ?? e.find((x) => x.kind === 'dataverse');
        if (real) setEnv((current) => (current === 'dev' ? real.key : current));
        setVersions(v);
        setOffline(false);
      })
      .catch(() => setOffline(true));
    loadHistory();
    return () => clearTimeout(timer.current);
  }, [key, loadHistory]);

  const envName = envs.find((e) => e.key === env)?.name ?? env;
  const simulated = (envs.find((e) => e.key === env)?.kind ?? 'simulated') === 'simulated';
  const hasReal = envs.some((e) => e.kind === 'dataverse');
  const connection = envs.find((e) => e.key === env)?.connection;
  const hasPortal = definition.journey.steps.some((x) => x.channel === 'portal');

  const validate = async () => {
    try {
      const r = await api.validate(definition);
      const errors = r.issues.filter((i) => i.severity === 'Error' || i.severity === 0).length;
      setValidation(r.valid ? L(lang, `Valid · ${r.issues.length} notes`, `صالح · ${r.issues.length} ملاحظات`) : L(lang, `${errors} errors`, `${errors} أخطاء`));
    } catch (e) {
      setValidation(String(e));
    }
  };

  const runPlan = async () => {
    setBusy('plan');
    setError(undefined);
    setJob(undefined);
    setAck(false);
    try {
      setPlan(await deployApi.plan(key, version, env));
      loadHistory();
    } catch (e) {
      setPlan(undefined);
      setError((e as Error).message);
    } finally {
      setBusy(undefined);
    }
  };

  const poll = (id: string) => {
    deployApi
      .job(id)
      .then((j) => {
        setJob(j);
        if (j.status === 'queued' || j.status === 'running') timer.current = setTimeout(() => poll(id), 700);
        else {
          setBusy(undefined);
          loadHistory();
        }
      })
      .catch((e) => {
        setError((e as Error).message);
        setBusy(undefined);
      });
  };

  const deploy = async () => {
    if (!plan) return;
    setBusy('deploy');
    setError(undefined);
    try {
      const started = await deployApi.deploy(key, version, { environment: env, acknowledgeWarnings: ack, allowDestructive: destructive, planJobId: plan.jobId });
      setJob(started);
      poll(started.id);
    } catch (e) {
      setError((e as Error).message);
      setBusy(undefined);
    }
  };

  const p = plan?.plan;
  const changes = p ? visibleChanges(p) : [];
  const deployable = canDeploy(p, ack) && !busy;
  const done = job && (job.status === 'succeeded' || job.status === 'failed');

  return (
    <>
      <PageHeader
        title={L(lang, 'Deploy', 'النشر')}
        subtitle={L(lang, 'Compare the design with an environment, review the plan, then deploy.', 'قارن التصميم مع البيئة، راجع الخطة، ثم انشر.')}
        actions={<Button onClick={validate}>{L(lang, 'Validate', 'تحقق')}</Button>}
      />
      {validation && (
        <MessageBar>
          <MessageBarBody>{validation}</MessageBarBody>
        </MessageBar>
      )}
      {offline && (
        <MessageBar intent="warning">
          <MessageBarBody>{L(lang, 'API not reachable: start the API to plan and deploy.', 'تعذر الوصول إلى الخادم: شغّل الخادم للتخطيط والنشر.')}</MessageBarBody>
        </MessageBar>
      )}
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}

      <div className={s.stack}>
        <Card className={s.card}>
          <div className={s.row}>
            <Field label={L(lang, 'Version', 'الإصدار')}>
              <Select value={version} onChange={(_, d) => { setVersion(d.value); setPlan(undefined); }}>
                {(versions.length ? versions.map((v) => v.version) : [definition.versioning.version]).map((v) => (
                  <option key={v} value={v}>
                    v{v} {versions.find((x) => x.version === v)?.status ?? ''}
                  </option>
                ))}
              </Select>
            </Field>
            <Field label={L(lang, 'Environment', 'البيئة')}>
              <Select value={env} onChange={(_, d) => { setEnv(d.value); setPlan(undefined); }}>
                {hasReal && (
                  <optgroup label={L(lang, 'Dataverse', 'Dataverse')}>
                    {envs.filter((e) => e.kind === 'dataverse').map((e) => (
                      <option key={e.key} value={e.key}>
                        {e.name}
                      </option>
                    ))}
                  </optgroup>
                )}
                <optgroup label={L(lang, 'Simulations (nothing is deployed)', 'محاكاة (لا يتم نشر شيء)')}>
                  {(envs.length ? envs.filter((e) => e.kind !== 'dataverse') : [{ key: 'dev', name: 'Dev (simulated)', kind: 'simulated', isProtected: false }]).map((e) => (
                    <option key={e.key} value={e.key}>
                      {e.name}
                    </option>
                  ))}
                </optgroup>
              </Select>
            </Field>
            <Button appearance="primary" onClick={runPlan} disabled={offline || !!busy}>
              {L(lang, 'Run plan', 'تشغيل الخطة')}
            </Button>
            <Button as="a" href={deployApi.exportUrl(key, version, false)} disabled={offline}>
              {L(lang, 'Export unmanaged', 'تصدير غير مُدار')}
            </Button>
            <Button as="a" href={deployApi.exportUrl(key, version, true)} disabled={offline}>
              {L(lang, 'Export managed', 'تصدير مُدار')}
            </Button>
            <Button as="a" href={deployApi.exportUrl(key, version, false, true)} disabled={offline}>
              {L(lang, 'Solution zip (pac import)', 'ملف الحل (pac import)')}
            </Button>
          </div>
          {simulated && (
            <MessageBar intent={hasReal ? 'warning' : 'error'} layout="multiline">
              <MessageBarBody>
                {hasReal
                  ? L(lang, `${envName} is a simulation: nothing is sent to Dataverse or Power Pages. Pick a Dataverse environment to deploy for real.`, `${envName} محاكاة: لا يُرسل شيء إلى Dataverse أو Power Pages. اختر بيئة Dataverse للنشر الفعلي.`)
                  : L(lang, 'No Dataverse environment is connected, so deploys here are only simulated and nothing reaches Dataverse or Power Pages. ', 'لا توجد بيئة Dataverse متصلة، لذلك عمليات النشر هنا محاكاة فقط ولا يصل شيء إلى Dataverse أو Power Pages. ')}
                {!hasReal && <Link href="/settings">{L(lang, 'Connect an environment in Settings', 'اربط بيئة من الإعدادات')}</Link>}
              </MessageBarBody>
            </MessageBar>
          )}
          {!simulated && connection && hasPortal && <ChosenSite environment={connection} lang={lang} />}
          {busy === 'plan' && <ProgressBar />}
          {!p && busy !== 'plan' && (
            <EmptyState icon={<ClipboardTaskListLtrRegular />} title={L(lang, 'No plan yet', 'لا توجد خطة بعد')}>
              {L(lang, `Run a plan to compare ${definition.metadata.name.en} v${version} with ${envName}. Nothing is changed until you deploy.`, `شغّل الخطة لمقارنة v${version} مع ${envName}. لا يتغير شيء حتى تنشر.`)}
            </EmptyState>
          )}
          {envs.find((e) => e.key === env)?.isProtected && (
            <Text size={200} className={s.muted}>
              {L(lang, 'This environment only accepts approved or published versions.', 'هذه البيئة تقبل الإصدارات المعتمدة أو المنشورة فقط.')}
            </Text>
          )}
        </Card>

        {p && (
          <Card className={s.card} aria-label={L(lang, 'Plan', 'الخطة')}>
            <Text as="h2" size={500} weight="semibold" className={s.cardTitle}>
              <ClipboardTaskListLtrRegular />
              {L(lang, `Plan for ${envName}`, `الخطة لـ ${envName}`)}
            </Text>
            <div className={s.sum}>
              <span className={s.tile}><b className={`${s.num} ${p.summary.create ? s.ok : ''}`}>{p.summary.create}</b>{L(lang, 'to create', 'للإنشاء')}</span>
              <span className={s.tile}><b className={`${s.num} ${p.summary.update ? s.warn : ''}`}>{p.summary.update}</b>{L(lang, 'to change', 'للتعديل')}</span>
              <span className={s.tile}><b className={`${s.num} ${p.summary.delete ? s.bad : ''}`}>{p.summary.delete}</b>{L(lang, 'to delete', 'للحذف')}</span>
              <span className={s.tile}><b className={s.num}>{p.summary.unchanged}</b>{L(lang, 'unchanged', 'دون تغيير')}</span>
              <span className={s.tile}><b className={`${s.num} ${p.summary.warnings ? s.warn : ''}`}>{p.summary.warnings}</b>{L(lang, 'warnings', 'تحذيرات')}</span>
              {p.summary.blocking > 0 && <span className={s.tile}><b className={`${s.num} ${s.bad}`}>{p.summary.blocking}</b>{L(lang, 'blocking', 'مانعة')}</span>}
            </div>
            {p.summary.retained > 0 && (
              <Text size={200} className={s.muted}>
                {L(lang, `${p.summary.retained} runtime records of earlier versions are kept for in-flight cases.`, `يتم الاحتفاظ بـ ${p.summary.retained} من سجلات الإصدارات السابقة للطلبات الجارية.`)}
              </Text>
            )}
            {!p.liveStateRead && (
              <Text size={200} className={s.warn}>
                {L(lang, 'The environment could not be read; the plan compares with the last deployment.', 'تعذرت قراءة البيئة؛ الخطة تقارن مع آخر نشر.')}
              </Text>
            )}

            {groupByTarget(changes).map((g) => (
              <details key={g.target} className={s.group}>
                <summary>
                  <Text weight="semibold">{TARGET_LABEL[g.target]?.[lang] ?? g.target}</Text>{' '}
                  <Text size={200} className={s.muted}>
                    {kindCounts(g.items)}
                  </Text>
                </summary>
                <ul className={s.list}>
                  {g.items.map((c) => (
                    <li key={`${c.kind}:${c.key}`} dir="auto">
                      {describeChange(c)}
                    </li>
                  ))}
                </ul>
              </details>
            ))}

            {p.warnings.length > 0 && (
              <MessageBar intent={p.summary.blocking ? 'error' : 'warning'} layout="multiline">
                <MessageBarBody>
                  <ul className={s.list}>
                    {p.warnings.map((w, i) => (
                      <li key={i}>
                        <Badge appearance="tint" color={w.severity === 'Blocking' ? 'danger' : w.severity === 'Warning' ? 'warning' : 'informative'}>
                          {w.severity}
                        </Badge>{' '}
                        {w.message}
                      </li>
                    ))}
                  </ul>
                </MessageBarBody>
              </MessageBar>
            )}

            <div className={s.row}>
              {p.requiresAcknowledgement && (
                <Checkbox checked={ack} onChange={(_, d) => setAck(!!d.checked)} label={L(lang, 'I reviewed these warnings', 'راجعت هذه التحذيرات')} />
              )}
              {p.summary.delete > 0 && (
                <Checkbox checked={destructive} onChange={(_, d) => setDestructive(!!d.checked)} label={L(lang, 'Allow deleting tables and columns (data loss)', 'السماح بحذف الجداول والأعمدة (فقدان بيانات)')} />
              )}
              <Button appearance="primary" disabled={!deployable || !p.summary.hasChanges || !!done} onClick={deploy}>
                {simulated ? L(lang, `Run simulated deploy on ${envName}`, `تشغيل نشر تجريبي على ${envName}`) : L(lang, `Deploy to ${envName}`, `النشر إلى ${envName}`)}
              </Button>
              {!p.summary.hasChanges && <Text className={s.muted}>{L(lang, 'Nothing to deploy: the environment matches the design.', 'لا شيء للنشر: البيئة مطابقة للتصميم.')}</Text>}
            </div>
          </Card>
        )}

        {job && (
          <Card className={s.card} aria-label={L(lang, 'Deployment log', 'سجل النشر')}>
            <div className={s.row}>
              <Text as="h2" size={500} weight="semibold" className={s.cardTitle}>
                <CloudArrowUpRegular />
                {L(lang, 'Deployment', 'النشر')}
              </Text>
              <Badge appearance="filled" color={job.status === 'succeeded' ? 'success' : job.status === 'failed' ? 'danger' : 'informative'}>
                {job.status}
              </Badge>
            </div>
            {!done && <ProgressBar />}
            <ol className={s.log} dir="ltr">
              {job.logs.map((l) => (
                <li key={l.seq} className={l.level === 'error' ? s.logBad : l.level === 'warning' ? s.logWarn : l.level === 'success' ? s.logOk : undefined}>
                  <span className={s.time}>{new Date(l.at).toLocaleTimeString('en-GB')}</span>
                  <span>{l.message}</span>
                </li>
              ))}
            </ol>
          </Card>
        )}

        {history.length > 0 && (
          <Card className={s.card}>
            <Text as="h2" size={500} weight="semibold" className={s.cardTitle}>
              <HistoryRegular />
              {L(lang, 'Recent runs', 'آخر العمليات')}
            </Text>
            <ul className={s.list}>
              {history.slice(0, 10).map((h) => (
                <li key={h.id}>
                  {new Date(h.createdAt).toLocaleString(lang === 'ar' ? 'ar-AE' : 'en-GB')} · {h.type} v{h.version} → {h.environment} · {h.status}
                  {h.summary ? ` · +${h.summary.create} ~${h.summary.update} −${h.summary.delete}` : ''}
                  {h.requestedBy ? ` · ${h.requestedBy}` : ''}
                </li>
              ))}
            </ul>
          </Card>
        )}
      </div>
    </>
  );
}
