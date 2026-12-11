import { useState } from 'react';
import { useLocation, useNavigate } from 'react-router';
import {
  Badge,
  Button,
  makeStyles,
  Popover,
  PopoverSurface,
  PopoverTrigger,
  ProgressBar,
  Text,
  tokens,
} from '@fluentui/react-components';
import { ArrowLeftRegular, ArrowRightRegular, CheckmarkCircleFilled, ChevronDownRegular, SparkleRegular, TaskListLtrRegular } from '@fluentui/react-icons';
import { useDefinition } from '@/state/DefinitionContext';
import { useAi } from '@/features/ai/AiContext';
import { useGuide } from './GuideContext';
import { Checklist } from './Checklist';
import { stepForPath, WIZARD } from './steps';
import { countText, G, leftText, stepOf, tr } from './strings';

const useStyles = makeStyles({
  bar: {
    display: 'flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalM,
    flexWrap: 'wrap',
    rowGap: tokens.spacingVerticalS,
    paddingBlock: tokens.spacingVerticalS,
    paddingInline: tokens.spacingHorizontalM,
    background: tokens.colorBrandBackground2,
    border: `1px solid ${tokens.colorBrandStroke2}`,
    borderRadius: tokens.borderRadiusLarge,
  },
  lead: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, minWidth: 0, flex: '1 1 360px' },
  badge: { whiteSpace: 'nowrap', flexShrink: 0 },
  goal: { color: tokens.colorNeutralForeground2, minWidth: 0 },
  next: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalXS, minWidth: 0, flex: '1 1 260px' },
  nextLabel: { color: tokens.colorNeutralForeground3, whiteSpace: 'nowrap' },
  nextText: { overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', minWidth: 0 },
  ok: { color: tokens.colorPaletteGreenForeground1, display: 'inline-flex', alignItems: 'center', gap: tokens.spacingHorizontalXS },
  tools: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, flexShrink: 0 },
  progress: { width: '96px' },
  surface: { width: 'min(480px, 92vw)', display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS },
  footer: {
    display: 'flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalM,
    marginBlockStart: 'auto',
    paddingBlockStart: tokens.spacingVerticalL,
    borderBlockStartWidth: '1px',
    borderBlockStartStyle: 'solid',
    borderBlockStartColor: tokens.colorNeutralStroke2,
  },
  spacer: { flex: 1 },
  hint: { color: tokens.colorNeutralForeground3 },
});

/** Guidance strip above every wizard page: where you are, what is missing, and Ask AI for this step. */
export function GuideStepBar() {
  const s = useStyles();
  const { lang } = useDefinition();
  const { results, guided } = useGuide();
  const ai = useAi();
  const navigate = useNavigate();
  const location = useLocation();
  const [open, setOpen] = useState(false);
  const index = stepForPath(location.pathname);
  if (!guided || index < 0) return null;
  const r = results[index];
  const firstMissing = r.items.find((i) => !i.done && i.required) ?? r.items.find((i) => !i.done);

  return (
    <section className={s.bar} aria-label={tr(G.setup, lang)} data-testid="guide-step-bar">
      <div className={s.lead}>
        <Badge appearance="filled" color="brand" shape="rounded" className={s.badge}>
          {stepOf(index + 1, WIZARD.length, lang)}
        </Badge>
        <Text size={300} className={s.goal}>
          {tr(r.step.goal, lang)}
        </Text>
      </div>
      <div className={s.next}>
        {firstMissing ? (
          <>
            <Text size={300} weight="semibold" className={s.nextLabel}>
              {tr(G.nextTodo, lang)}
            </Text>
            <Text size={300} className={s.nextText}>
              {tr(firstMissing.label, lang)}
            </Text>
            {firstMissing.to && firstMissing.to !== `${location.pathname}${location.search}` && (
              <Button size="small" appearance="transparent" onClick={() => navigate(firstMissing.to!)}>
                {tr(G.fix, lang)}
              </Button>
            )}
          </>
        ) : (
          <Text size={300} className={s.ok}>
            <CheckmarkCircleFilled /> {tr(G.allDone, lang)}
          </Text>
        )}
      </div>
      <div className={s.tools}>
        <ProgressBar className={s.progress} value={r.total ? r.done / r.total : 0} thickness="large" color={r.requiredLeft ? 'brand' : 'success'} aria-label={countText(r.done, r.total, lang)} />
        <Popover open={open} onOpenChange={(_, d) => setOpen(d.open)} positioning="below-end" trapFocus>
          <PopoverTrigger disableButtonEnhancement>
            <Button size="small" icon={<TaskListLtrRegular />} iconPosition="before">
              {tr(G.checklist, lang)} · {r.requiredLeft ? leftText(r.requiredLeft, lang) : countText(r.done, r.total, lang)} <ChevronDownRegular />
            </Button>
          </PopoverTrigger>
          <PopoverSurface className={s.surface}>
            <Text weight="semibold">{tr(r.step.label, lang)}</Text>
            <Checklist step={r.step} items={r.items} onNavigate={() => setOpen(false)} />
          </PopoverSurface>
        </Popover>
        {ai.enabled && (
          <Button size="small" appearance="primary" icon={<SparkleRegular />} onClick={() => ai.openPanel({ prompt: tr(r.step.ai.prompt, lang), page: r.step.ai.page })}>
            {tr(G.askAi, lang)}
          </Button>
        )}
      </div>
    </section>
  );
}

/** Back / Next along the wizard at the bottom of every page. */
export function GuideStepFooter() {
  const s = useStyles();
  const { lang } = useDefinition();
  const { results } = useGuide();
  const navigate = useNavigate();
  const location = useLocation();
  const index = stepForPath(location.pathname);
  if (index < 0) return null;
  const ar = lang === 'ar';
  const prev = WIZARD[index - 1];
  const next = WIZARD[index + 1];
  const r = results[index];
  return (
    <nav className={s.footer} aria-label={tr(G.setup, lang)}>
      {prev ? (
        <Button appearance="subtle" icon={ar ? <ArrowRightRegular /> : <ArrowLeftRegular />} onClick={() => navigate(`/${prev.route}`)}>
          {tr(G.back, lang)}: {tr(prev.label, lang)}
        </Button>
      ) : (
        <Button appearance="subtle" icon={ar ? <ArrowRightRegular /> : <ArrowLeftRegular />} onClick={() => navigate('/guide')}>
          {tr(G.overview, lang)}
        </Button>
      )}
      <span className={s.spacer} />
      {r.requiredLeft > 0 && (
        <Text size={200} className={s.hint}>
          {leftText(r.requiredLeft, lang)}
        </Text>
      )}
      <Button
        appearance="primary"
        icon={ar ? <ArrowLeftRegular /> : <ArrowRightRegular />}
        iconPosition="after"
        onClick={() => navigate(next ? `/${next.route}` : '/guide')}
      >
        {next ? `${tr(G.next, lang)}: ${tr(next.label, lang)}` : tr(G.finish, lang)}
      </Button>
    </nav>
  );
}
