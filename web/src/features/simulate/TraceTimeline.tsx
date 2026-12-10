import { useState } from 'react';
import { Badge, Button, makeStyles, mergeClasses, Text, tokens } from '@fluentui/react-components';
import { t, type Lang } from '@/shared/i18n';
import type { RuleCheck, RuleTrace, TraceEntry } from './types';
import { formatMessage, UI } from './messages';

const useStyles = makeStyles({
  list: { listStyle: 'none', margin: 0, padding: 0 },
  item: {
    position: 'relative',
    paddingInlineStart: '32px',
    paddingBottom: tokens.spacingVerticalM,
    cursor: 'pointer',
    borderRadius: tokens.borderRadiusMedium,
    ':hover': { background: tokens.colorNeutralBackground1Hover },
  },
  selected: { background: tokens.colorBrandBackground2 },
  line: {
    position: 'absolute',
    insetInlineStart: '10px',
    top: '22px',
    bottom: 0,
    width: '2px',
    background: tokens.colorNeutralStroke2,
  },
  bullet: {
    position: 'absolute',
    insetInlineStart: 0,
    top: '2px',
    width: '22px',
    height: '22px',
    borderRadius: '50%',
    display: 'grid',
    placeItems: 'center',
    color: tokens.colorNeutralForegroundOnBrand,
    fontSize: '11px',
    fontWeight: 700,
    background: tokens.colorPaletteGreenBackground3,
  },
  gateway: { background: tokens.colorNeutralForeground3, borderRadius: '4px', rotate: '45deg', scale: '0.8' },
  endBad: { background: tokens.colorPaletteRedBackground3 },
  cancel: { background: tokens.colorNeutralStroke1 },
  head: { display: 'flex', flexWrap: 'wrap', gap: tokens.spacingHorizontalS, alignItems: 'center' },
  why: { color: tokens.colorNeutralForeground2, display: 'block' },
  badges: { display: 'flex', flexWrap: 'wrap', gap: tokens.spacingHorizontalXS, marginTop: tokens.spacingVerticalXXS },
  rules: { marginTop: tokens.spacingVerticalXS, paddingInlineStart: tokens.spacingHorizontalM, borderInlineStartWidth: "2px", borderInlineStartStyle: "solid", borderInlineStartColor: tokens.colorNeutralStroke2 },
  ruleLine: { display: 'block', fontFamily: tokens.fontFamilyMonospace, fontSize: tokens.fontSizeBase200 },
  ok: { color: tokens.colorPaletteGreenForeground1 },
  bad: { color: tokens.colorPaletteRedForeground1 },
  time: { color: tokens.colorNeutralForeground3 },
});

const GATEWAYS = new Set(['decision', 'parallelSplit', 'parallelJoin']);

export function formatTime(iso: string, lang: Lang): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  // Show the wall-clock time of the case calendar (the offset in the string), not the browser's zone.
  const m = /T(\d\d:\d\d)/.exec(iso);
  const date = iso.slice(0, 10);
  const label = new Date(`${date}T12:00:00Z`).toLocaleDateString(lang === 'ar' ? 'ar-AE' : 'en-GB', {
    weekday: 'short',
    day: 'numeric',
    month: 'short',
    timeZone: 'UTC',
  });
  return `${label} ${m?.[1] ?? ''}`;
}

interface Props {
  trace: TraceEntry[];
  lang: Lang;
  selectedSeq?: number;
  onSelect: (e: TraceEntry) => void;
}

export function TraceTimeline({ trace, lang, selectedSeq, onSelect }: Props) {
  const s = useStyles();
  return (
    <ol className={s.list} aria-label={UI.path[lang]}>
      {trace.map((e) => (
        <TraceItem key={e.seq} entry={e} lang={lang} selected={e.seq === selectedSeq} onSelect={() => onSelect(e)} />
      ))}
    </ol>
  );
}

function TraceItem({ entry: e, lang, selected, onSelect }: { entry: TraceEntry; lang: Lang; selected: boolean; onSelect: () => void }) {
  const s = useStyles();
  const [showRules, setShowRules] = useState(false);
  const L = (x: { en: string; ar: string }) => x[lang];
  const gateway = GATEWAYS.has(e.stepType ?? '');
  const badEnd = e.kind === 'end' && e.stepId !== null && e.reasons.some((r) => r.code === 'case.ended' && r.args.result !== 'success');
  const bulletClass = mergeClasses(s.bullet, gateway && s.gateway, badEnd && s.endBad, e.kind === 'cancel' && s.cancel);
  const symbol = e.kind === 'cancel' ? '×' : e.kind === 'end' ? '■' : gateway ? '' : '✓';
  const outcomeBad = /reject|fail|refus|return/i.test(e.outcomeId ?? '');

  return (
    <li
      className={mergeClasses(s.item, selected && s.selected)}
      onClick={onSelect}
      data-testid={`trace-${e.seq}`}
      aria-current={selected ? 'step' : undefined}
    >
      <span className={s.line} />
      <span className={bulletClass} aria-hidden>{symbol}</span>
      <div className={s.head}>
        <Text weight="semibold">{t(e.stepName ?? undefined, lang) || e.stepId}</Text>
        {e.visit > 1 && <Badge appearance="outline">×{e.visit}</Badge>}
        {e.branch && <Badge appearance="tint" color="informative">∥ {e.branch}</Badge>}
        {e.assignee && e.assignee.kind !== 'none' && <Text>· {e.assignee.name}</Text>}
        {e.outcomeId && (
          <Badge color={outcomeBad ? 'danger' : 'success'} appearance={e.outcomeAssumed ? 'outline' : 'filled'}>
            {t(e.outcomeLabel ?? undefined, lang) || e.outcomeId}
            {e.outcomeAssumed ? ` (${L(UI.assumed)})` : ''}
          </Badge>
        )}
        {e.kind === 'cancel' && <Badge color="subtle">{L(UI.cancelled)}</Badge>}
        {e.sla && (
          <Badge color={e.sla.breached ? 'danger' : 'informative'} appearance="tint">
            SLA {L(UI.due)} {formatTime(e.sla.dueAt, lang)}
            {e.sla.breached ? ` · ${L(UI.breached)}` : ''}
          </Badge>
        )}
        <Text size={200} className={s.time}>
          {formatTime(e.enteredAt, lang)}
          {e.completedAt !== e.enteredAt ? ` → ${formatTime(e.completedAt, lang)}` : ''}
        </Text>
      </div>
      {e.reasons.map((r, i) => (
        <Text key={i} size={200} className={s.why}>{formatMessage(r, lang)}</Text>
      ))}
      {e.actions.length > 0 && (
        <div className={s.badges} aria-label={L(UI.actions)}>
          {e.actions.map((a, i) => (
            <Badge key={i} appearance={a.skipped ? 'outline' : 'tint'} color={a.trigger.startsWith('sla') ? 'warning' : 'brand'} title={a.detail ?? a.trigger}>
              ⚡ {a.name ?? a.actionId}
              {a.skipped ? ` (${L(UI.skipped)})` : ''}
            </Badge>
          ))}
        </div>
      )}
      {e.rules.length > 0 && (
        <>
          <Button
            size="small"
            appearance="transparent"
            onClick={(ev) => {
              ev.stopPropagation();
              setShowRules(!showRules);
            }}
          >
            {L(UI.rules)} ({e.rules.length}) {showRules ? '▾' : '▸'}
          </Button>
          {showRules && (
            <div className={s.rules}>
              {e.rules.map((r, i) => (
                <RuleCheckView key={i} check={r} lang={lang} />
              ))}
            </div>
          )}
        </>
      )}
    </li>
  );
}

function RuleCheckView({ check, lang }: { check: RuleCheck; lang: Lang }) {
  const s = useStyles();
  const label = t(check.label ?? undefined, lang);
  return (
    <div>
      <Text size={200} weight="semibold" className={check.matched ? s.ok : s.bad}>
        {check.matched ? '✓' : '✗'} {check.source} {check.id}
        {label ? ` · ${label}` : ''}
      </Text>
      <RuleTree trace={check.trace} depth={0} />
    </div>
  );
}

export function RuleTree({ trace, depth }: { trace: RuleTrace; depth: number }) {
  const s = useStyles();
  return (
    <>
      <Text className={mergeClasses(s.ruleLine, trace.result ? s.ok : s.bad)} style={{ paddingInlineStart: `${depth * 14}px` }}>
        {trace.text}
      </Text>
      {trace.children?.map((c, i) => (
        <RuleTree key={i} trace={c} depth={depth + 1} />
      ))}
    </>
  );
}
