import { NavLink } from 'react-router';
import { makeStyles, mergeClasses, ProgressBar, shorthands, Text, tokens } from '@fluentui/react-components';
import { CheckmarkFilled, HomeFilled, HomeRegular } from '@fluentui/react-icons';
import { useDefinition } from '@/state/DefinitionContext';
import { useGuide } from './GuideContext';
import { PHASES } from './steps';
import { G, leftText, tr } from './strings';

const useStyles = makeStyles({
  nav: { display: 'flex', flexDirection: 'column', gap: '2px' },
  head: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXS, paddingInline: tokens.spacingHorizontalM, paddingBlockEnd: tokens.spacingVerticalS },
  headRow: { display: 'flex', justifyContent: 'space-between', alignItems: 'baseline', whiteSpace: 'nowrap' },
  muted: { color: tokens.colorNeutralForeground3 },
  group: {
    paddingInline: tokens.spacingHorizontalM,
    paddingBlock: `${tokens.spacingVerticalM} ${tokens.spacingVerticalXS}`,
    color: tokens.colorNeutralForeground3,
    fontSize: tokens.fontSizeBase200,
    fontWeight: tokens.fontWeightSemibold,
    whiteSpace: 'nowrap',
  },
  groupCollapsed: { height: '1px', padding: 0, marginBlock: tokens.spacingVerticalS, marginInline: tokens.spacingHorizontalS, background: tokens.colorNeutralStroke2, overflow: 'hidden', color: 'transparent' },
  link: {
    position: 'relative',
    display: 'flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalS,
    minHeight: '40px',
    paddingInline: tokens.spacingHorizontalS,
    borderRadius: tokens.borderRadiusMedium,
    color: tokens.colorNeutralForeground2,
    textDecoration: 'none',
    fontSize: tokens.fontSizeBase300,
    whiteSpace: 'nowrap',
    overflow: 'hidden',
    ':hover': { background: tokens.colorNeutralBackground1Hover, color: tokens.colorNeutralForeground1 },
    ':focus-visible': { outline: `2px solid ${tokens.colorStrokeFocus2}`, outlineOffset: '-2px' },
  },
  active: {
    background: tokens.colorBrandBackground2,
    color: tokens.colorBrandForeground1,
    fontWeight: tokens.fontWeightSemibold,
    ':hover': { background: tokens.colorBrandBackground2Hover, color: tokens.colorBrandForeground1 },
  },
  bullet: {
    position: 'relative',
    flexShrink: 0,
    width: '26px',
    height: '26px',
    borderRadius: tokens.borderRadiusCircular,
    display: 'inline-flex',
    alignItems: 'center',
    justifyContent: 'center',
    fontSize: tokens.fontSizeBase200,
    fontWeight: tokens.fontWeightSemibold,
    ...shorthands.border('1.5px', 'solid', tokens.colorNeutralStroke1),
    color: tokens.colorNeutralForeground2,
    background: tokens.colorNeutralBackground1,
  },
  bulletDone: { background: tokens.colorPaletteGreenBackground3, ...shorthands.borderColor(tokens.colorPaletteGreenBackground3), color: tokens.colorNeutralForegroundOnBrand },
  bulletProgress: { ...shorthands.borderColor(tokens.colorBrandStroke1), color: tokens.colorBrandForeground1 },
  bulletActive: { background: tokens.colorBrandBackground, ...shorthands.borderColor(tokens.colorBrandBackground), color: tokens.colorNeutralForegroundOnBrand },
  dot: {
    position: 'absolute',
    insetBlockStart: '-2px',
    insetInlineEnd: '-2px',
    width: '8px',
    height: '8px',
    borderRadius: tokens.borderRadiusCircular,
    background: tokens.colorPaletteRedBackground3,
    ...shorthands.border('1.5px', 'solid', tokens.colorNeutralBackground1),
  },
  text: { display: 'flex', flexDirection: 'column', minWidth: 0, lineHeight: tokens.lineHeightBase200 },
  label: { overflow: 'hidden', textOverflow: 'ellipsis' },
  sub: { fontSize: tokens.fontSizeBase100, color: tokens.colorNeutralForeground3, fontWeight: tokens.fontWeightRegular },
  hidden: { ...shorthands.borderWidth(0), clip: 'rect(0 0 0 0)', clipPath: 'inset(50%)', height: '1px', width: '1px', overflow: 'hidden', position: 'absolute', whiteSpace: 'nowrap' },
  home: { '& svg': { fontSize: '20px', flexShrink: 0, marginInline: '3px' } },
});

/** Sidebar in guided mode: the numbered path with a completeness marker per step. */
export function GuideNav({ collapsed }: { collapsed: boolean }) {
  const s = useStyles();
  const { lang } = useDefinition();
  const { results, percent } = useGuide();

  return (
    <nav className={s.nav} aria-label="Designer sections">
      {!collapsed && (
        <div className={s.head}>
          <div className={s.headRow}>
            <Text size={200} weight="semibold">
              {tr(G.setup, lang)}
            </Text>
            <Text size={200} className={s.muted}>
              {percent}%
            </Text>
          </div>
          <ProgressBar value={percent / 100} thickness="large" color={percent === 100 ? 'success' : 'brand'} aria-label={`${tr(G.setup, lang)} ${percent}%`} />
        </div>
      )}
      <NavLink to="/guide" end title={collapsed ? tr(G.overview, lang) : undefined} className={({ isActive }) => mergeClasses(s.link, s.home, isActive && s.active)}>
        {({ isActive }) => (
          <>
            {isActive ? <HomeFilled /> : <HomeRegular />}
            <span className={collapsed ? s.hidden : s.label}>{tr(G.overview, lang)}</span>
          </>
        )}
      </NavLink>
      {PHASES.map((p) => (
        <div key={p.id} className={s.nav} role="group" aria-label={tr(p.label, lang)}>
          <div className={mergeClasses(s.group, collapsed && s.groupCollapsed)} aria-hidden="true">
            {tr(p.label, lang)}
          </div>
          {results
            .filter((r) => r.step.phase === p.id)
            .map((r) => {
              const status = r.state === 'done' ? tr(G.stateDone, lang) : r.requiredLeft ? leftText(r.requiredLeft, lang) : tr(G.stateTodo, lang);
              return (
                <NavLink
                  key={r.step.id}
                  to={`/${r.step.route}`}
                  title={collapsed ? `${r.index + 1}. ${tr(r.step.label, lang)} (${status})` : undefined}
                  className={({ isActive }) => mergeClasses(s.link, isActive && s.active)}
                  data-state={r.state}
                >
                  {({ isActive }) => (
                    <>
                      <span
                        className={mergeClasses(
                          s.bullet,
                          r.state === 'done' && s.bulletDone,
                          r.state === 'inProgress' && s.bulletProgress,
                          isActive && r.state !== 'done' && s.bulletActive,
                        )}
                        aria-hidden="true"
                      >
                        {r.state === 'done' ? <CheckmarkFilled /> : r.index + 1}
                        {collapsed && r.requiredLeft > 0 && <span className={s.dot} />}
                      </span>
                      <span className={collapsed ? s.hidden : s.text}>
                        <span className={s.label}>{tr(r.step.label, lang)}</span>
                        <span className={s.sub}>{status}</span>
                      </span>
                    </>
                  )}
                </NavLink>
              );
            })}
        </div>
      ))}
    </nav>
  );
}
