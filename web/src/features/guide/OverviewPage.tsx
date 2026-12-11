import { useNavigate } from 'react-router';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  makeStyles,
  mergeClasses,
  ProgressBar,
  Text,
  tokens,
} from '@fluentui/react-components';
import { ArrowLeftRegular, ArrowRightRegular, CheckmarkCircleFilled, SparkleRegular } from '@fluentui/react-icons';
import { useDefinition } from '@/state/DefinitionContext';
import { useAi } from '@/features/ai/AiContext';
import { t } from '@/shared/i18n';
import { useGuide } from './GuideContext';
import { PHASES } from './steps';
import { countText, G, leftText, tr } from './strings';

const useStyles = makeStyles({
  hero: {
    display: 'flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalXXL,
    flexWrap: 'wrap',
    padding: tokens.spacingHorizontalXXL,
    background: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusXLarge,
    boxShadow: tokens.shadow2,
  },
  heroText: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS, flex: '1 1 420px', minWidth: 0 },
  title: { margin: 0 },
  sub: { color: tokens.colorNeutralForeground3, maxWidth: '72ch' },
  heroSide: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS, flex: '0 1 320px', minWidth: '240px' },
  heroActions: { display: 'flex', gap: tokens.spacingHorizontalS, flexWrap: 'wrap' },
  big: { fontSize: tokens.fontSizeHero800, fontWeight: tokens.fontWeightSemibold, lineHeight: 1 },
  phase: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS },
  grid: { display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(280px, 1fr))', gap: tokens.spacingHorizontalL },
  card: { cursor: 'pointer', height: '100%' },
  current: { outline: `2px solid ${tokens.colorBrandStroke1}` },
  num: {
    width: '32px',
    height: '32px',
    borderRadius: tokens.borderRadiusCircular,
    display: 'inline-flex',
    alignItems: 'center',
    justifyContent: 'center',
    background: tokens.colorNeutralBackground3,
    color: tokens.colorNeutralForeground2,
    fontWeight: tokens.fontWeightSemibold,
    '& svg': { fontSize: '18px' },
  },
  numDone: { background: tokens.colorPaletteGreenBackground3, color: tokens.colorNeutralForegroundOnBrand },
  numProgress: { background: tokens.colorBrandBackground2, color: tokens.colorBrandForeground1 },
  goal: { color: tokens.colorNeutralForeground3 },
  foot: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, marginBlockStart: 'auto' },
  missing: { margin: 0, paddingInlineStart: tokens.spacingHorizontalL, color: tokens.colorNeutralForeground2, fontSize: tokens.fontSizeBase200 },
});

/** Start page of the guided designer: overall progress, the next step, and every step's status. */
export function OverviewPage() {
  const s = useStyles();
  const { definition, lang } = useDefinition();
  const { results, nextUp, percent } = useGuide();
  const ai = useAi();
  const navigate = useNavigate();
  const ar = lang === 'ar';
  const Next = ar ? ArrowLeftRegular : ArrowRightRegular;
  const started = results.some((r) => r.done > 0);

  return (
    <>
      <section className={s.hero}>
        <div className={s.heroText}>
          <Text as="h1" size={700} weight="semibold" className={s.title}>
            {t(definition.metadata.name, lang)}
          </Text>
          <Text size={300} className={s.sub}>
            {tr(G.overviewSub, lang)}
          </Text>
          <div className={s.heroActions}>
            {nextUp ? (
              <Button appearance="primary" size="large" icon={<Next />} iconPosition="after" onClick={() => navigate(`/${nextUp.step.route}`)}>
                {tr(started ? G.continue : G.start, lang)}: {tr(nextUp.step.label, lang)}
              </Button>
            ) : (
              <Badge size="extra-large" appearance="tint" color="success" icon={<CheckmarkCircleFilled />}>
                {tr(G.ready, lang)}
              </Badge>
            )}
            {ai.enabled && nextUp && (
              <Button size="large" icon={<SparkleRegular />} onClick={() => ai.openPanel({ prompt: tr(nextUp.step.ai.prompt, lang), page: nextUp.step.ai.page })}>
                {tr(G.askAi, lang)}
              </Button>
            )}
          </div>
        </div>
        <div className={s.heroSide}>
          <Text className={s.big}>{percent}%</Text>
          <ProgressBar value={percent / 100} thickness="large" color={percent === 100 ? 'success' : 'brand'} aria-label={`${tr(G.setup, lang)} ${percent}%`} />
          <Text size={200} className={s.goal}>
            {tr(G.setup, lang)} · {countText(results.filter((r) => r.state === 'done').length, results.length, lang)}
          </Text>
        </div>
      </section>

      {PHASES.map((p) => (
        <section key={p.id} className={s.phase}>
          <Text as="h2" size={400} weight="semibold">
            {tr(p.label, lang)}
          </Text>
          <div className={s.grid}>
            {results
              .filter((r) => r.step.phase === p.id)
              .map((r) => {
                const missing = r.items.filter((i) => !i.done && i.required).slice(0, 3);
                return (
                  <Card
                    key={r.step.id}
                    className={mergeClasses(s.card, nextUp?.step.id === r.step.id && s.current)}
                    onClick={() => navigate(`/${r.step.route}`)}
                    data-testid={`guide-card-${r.step.id}`}
                    focusMode="off"
                  >
                    <CardHeader
                      image={
                        <span className={mergeClasses(s.num, r.state === 'done' && s.numDone, r.state === 'inProgress' && s.numProgress)}>
                          {r.state === 'done' ? <CheckmarkCircleFilled /> : r.index + 1}
                        </span>
                      }
                      header={<Text weight="semibold">{tr(r.step.label, lang)}</Text>}
                      description={
                        <Text size={200} className={s.goal}>
                          {tr(r.step.goal, lang)}
                        </Text>
                      }
                    />
                    {missing.length > 0 && (
                      <ul className={s.missing}>
                        {missing.map((i) => (
                          <li key={i.id}>{tr(i.label, lang)}</li>
                        ))}
                      </ul>
                    )}
                    <div className={s.foot}>
                      <Badge appearance="tint" color={r.state === 'done' ? 'success' : r.state === 'inProgress' ? 'brand' : 'informative'}>
                        {r.state === 'done' ? tr(G.stateDone, lang) : r.state === 'inProgress' ? tr(G.stateProgress, lang) : tr(G.stateTodo, lang)}
                      </Badge>
                      <Text size={200} className={s.goal}>
                        {r.requiredLeft ? leftText(r.requiredLeft, lang) : countText(r.done, r.total, lang)}
                      </Text>
                      <span style={{ flex: 1 }} />
                      <Button
                        appearance={nextUp?.step.id === r.step.id ? 'primary' : 'secondary'}
                        size="small"
                        onClick={(e) => {
                          e.stopPropagation();
                          navigate(`/${r.step.route}`);
                        }}
                      >
                        {r.state === 'done' ? tr(G.review, lang) : tr(G.open, lang)}
                      </Button>
                    </div>
                  </Card>
                );
              })}
          </div>
        </section>
      ))}
    </>
  );
}
