import { useState } from 'react';
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router';
import {
  Button,
  Divider,
  makeStyles,
  MessageBar,
  MessageBarBody,
  mergeClasses,
  shorthands,
  Text,
  tokens,
  Tooltip,
} from '@fluentui/react-components';
import {
  ArrowLeftRegular,
  ArrowRightRegular,
  bundleIcon,
  LocalLanguageRegular,
  PanelLeftContractRegular,
  PanelLeftExpandRegular,
  PanelRightContractRegular,
  PanelRightExpandRegular,
  SettingsFilled,
  SettingsRegular,
  WeatherMoonRegular,
  WeatherSunnyRegular,
} from '@fluentui/react-icons';
import { TABS, type TabDef } from './tabs';
import { ServiceBar } from './ServiceBar';
import { useDefinition } from '@/state/DefinitionContext';
import { useThemeMode } from '@/shared/theme';
import { AiProvider } from '@/features/ai/AiContext';
import { AiPanel } from '@/features/ai/AiPanel';
import { AskAiButton } from '@/features/ai/AskAiButton';

const Settings = bundleIcon(SettingsFilled, SettingsRegular);

const useStyles = makeStyles({
  root: {
    display: 'grid',
    gridTemplateColumns: 'auto minmax(0, 1fr)',
    gridTemplateRows: '56px minmax(0, 1fr)',
    height: '100vh',
    background: tokens.colorNeutralBackground3,
  },
  header: {
    gridColumn: '1 / -1',
    display: 'flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalM,
    paddingInline: tokens.spacingHorizontalL,
    background: tokens.colorNeutralBackground1,
    borderBlockEndWidth: '1px',
    borderBlockEndStyle: 'solid',
    borderBlockEndColor: tokens.colorNeutralStroke2,
    minWidth: 0,
  },
  brand: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, flexShrink: 0, textDecoration: 'none', color: 'inherit' },
  brandName: { '@media (max-width: 1100px)': { display: 'none' } },
  headerTools: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalXS, flexShrink: 0 },
  divider: { flexGrow: 0, height: '24px' },
  side: {
    display: 'flex',
    flexDirection: 'column',
    width: '232px',
    paddingBlock: tokens.spacingVerticalM,
    paddingInline: tokens.spacingHorizontalS,
    background: tokens.colorNeutralBackground1,
    borderInlineEndWidth: '1px',
    borderInlineEndStyle: 'solid',
    borderInlineEndColor: tokens.colorNeutralStroke2,
    overflowY: 'auto',
    transitionProperty: 'width',
    transitionDuration: tokens.durationNormal,
    transitionTimingFunction: tokens.curveEasyEase,
    '@media (prefers-reduced-motion: reduce)': { transitionDuration: '0s' },
  },
  sideCollapsed: { width: '60px' },
  nav: { display: 'flex', flexDirection: 'column', gap: '2px' },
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
    gap: tokens.spacingHorizontalM,
    minHeight: '40px',
    paddingInline: tokens.spacingHorizontalM,
    borderRadius: tokens.borderRadiusMedium,
    color: tokens.colorNeutralForeground2,
    textDecoration: 'none',
    fontSize: tokens.fontSizeBase300,
    whiteSpace: 'nowrap',
    overflow: 'hidden',
    '& svg': { fontSize: '20px', flexShrink: 0 },
    ':hover': { background: tokens.colorNeutralBackground1Hover, color: tokens.colorNeutralForeground1 },
    ':focus-visible': { outline: `2px solid ${tokens.colorStrokeFocus2}`, outlineOffset: '-2px' },
  },
  active: {
    background: tokens.colorBrandBackground2,
    color: tokens.colorBrandForeground1,
    fontWeight: tokens.fontWeightSemibold,
    ':hover': { background: tokens.colorBrandBackground2Hover, color: tokens.colorBrandForeground1 },
    '::before': {
      content: '""',
      position: 'absolute',
      insetInlineStart: 0,
      insetBlock: '10px',
      width: '3px',
      borderRadius: tokens.borderRadiusCircular,
      background: tokens.colorBrandForeground1,
    },
  },
  label: { overflow: 'hidden', textOverflow: 'ellipsis' },
  hidden: { ...shorthands.borderWidth(0), clip: 'rect(0 0 0 0)', clipPath: 'inset(50%)', height: '1px', width: '1px', overflow: 'hidden', position: 'absolute', whiteSpace: 'nowrap' },
  sideFoot: { marginBlockStart: 'auto', display: 'flex', flexDirection: 'column', gap: '2px', paddingBlockStart: tokens.spacingVerticalM },
  collapse: { justifyContent: 'flex-start', minHeight: '40px', paddingInline: tokens.spacingHorizontalM, color: tokens.colorNeutralForeground3, fontWeight: tokens.fontWeightRegular },
  main: {
    overflow: 'auto',
    paddingBlock: tokens.spacingVerticalXL,
    paddingInline: 'clamp(16px, 2.5vw, 32px)',
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalL,
  },
  footer: {
    display: 'flex',
    justifyContent: 'flex-end',
    marginBlockStart: 'auto',
    paddingBlockStart: tokens.spacingVerticalL,
    borderBlockStartWidth: '1px',
    borderBlockStartStyle: 'solid',
    borderBlockStartColor: tokens.colorNeutralStroke2,
  },
});

/** Product mark: three connected steps on the brand tile. */
function Mark() {
  return (
    <svg width="28" height="28" viewBox="0 0 28 28" aria-hidden="true">
      <defs>
        <linearGradient id="vsd-mark" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stopColor="#3E69DC" />
          <stop offset="1" stopColor="#183E98" />
        </linearGradient>
      </defs>
      <rect width="28" height="28" rx="7" fill="url(#vsd-mark)" />
      <path d="M8 9.5h6.5a3.5 3.5 0 0 1 0 7H13a3.5 3.5 0 0 0 0 7" fill="none" stroke="#fff" strokeOpacity=".55" strokeWidth="1.6" />
      <circle cx="8" cy="9.5" r="2.6" fill="#fff" />
      <circle cx="18" cy="13" r="2.6" fill="#B6C8F4" />
      <circle cx="13" cy="23.5" r="2.2" fill="#fff" />
    </svg>
  );
}

const NAV_KEY = 'vsd.nav.collapsed';
const readCollapsed = () => {
  try {
    return localStorage.getItem(NAV_KEY) === '1';
  } catch {
    return false;
  }
};

export function AppShell() {
  const s = useStyles();
  const { lang, setLang } = useDefinition();
  const { mode, setMode } = useThemeMode();
  const location = useLocation();
  const navigate = useNavigate();
  const [error, setError] = useState<string>();
  const [collapsed, setCollapsedState] = useState(readCollapsed);
  const setCollapsed = (v: boolean) => {
    setCollapsedState(v);
    try {
      localStorage.setItem(NAV_KEY, v ? '1' : '0');
    } catch {
      /* ignore */
    }
  };
  const ar = lang === 'ar';
  const L = (en: string, arText: string) => (ar ? arText : en);
  const current = TABS.findIndex((tab) => location.pathname.startsWith(`/${tab.id}`));
  const next = current >= 0 && current < TABS.length - 1 ? TABS[current + 1] : undefined;
  const NextIcon = ar ? ArrowLeftRegular : ArrowRightRegular;
  // The collapse arrow points toward the sidebar edge in both directions.
  const CollapseIcon = collapsed ? (ar ? PanelRightExpandRegular : PanelLeftExpandRegular) : ar ? PanelRightContractRegular : PanelLeftContractRegular;

  const item = (tab: Pick<TabDef, 'id' | 'icon' | 'activeIcon'> & { text: string }) => (
    <NavLink
      key={tab.id}
      to={`/${tab.id}`}
      title={collapsed ? tab.text : undefined}
      className={({ isActive }) => mergeClasses(s.link, isActive && s.active)}
    >
      {({ isActive }) => (
        <>
          {isActive ? tab.activeIcon : tab.icon}
          <span className={collapsed ? s.hidden : s.label}>{tab.text}</span>
        </>
      )}
    </NavLink>
  );

  const groups: { id: TabDef['group']; en: string; ar: string }[] = [
    { id: 'design', en: 'Design', ar: 'التصميم' },
    { id: 'ship', en: 'Test and release', ar: 'الاختبار والإصدار' },
  ];

  return (
    <AiProvider>
      <div className={s.root}>
        <header className={s.header}>
          <NavLink to="/journey" className={s.brand} aria-label={L('Visual Service Designer', 'مصمم الخدمات')}>
            <Mark />
            <Text weight="semibold" size={400} className={s.brandName}>
              {L('Service Designer', 'مصمم الخدمات')}
            </Text>
          </NavLink>
          <Divider vertical className={s.divider} />
          <ServiceBar onError={setError} />
          <div className={s.headerTools}>
            <AskAiButton />
            <Tooltip content={mode === 'dark' ? L('Light theme', 'المظهر الفاتح') : L('Dark theme', 'المظهر الداكن')} relationship="label">
              <Button appearance="subtle" icon={mode === 'dark' ? <WeatherSunnyRegular /> : <WeatherMoonRegular />} onClick={() => setMode(mode === 'dark' ? 'light' : 'dark')} />
            </Tooltip>
            <Button appearance="subtle" icon={<LocalLanguageRegular />} onClick={() => setLang(ar ? 'en' : 'ar')} aria-label="Toggle language">
              {ar ? 'English' : 'العربية'}
            </Button>
          </div>
        </header>

        <aside className={mergeClasses(s.side, collapsed && s.sideCollapsed)}>
          <nav className={s.nav} aria-label="Designer sections">
            {groups.map((g) => (
              <div key={g.id} className={s.nav} role="group" aria-label={ar ? g.ar : g.en}>
                <div className={mergeClasses(s.group, collapsed && s.groupCollapsed)} aria-hidden="true">
                  {ar ? g.ar : g.en}
                </div>
                {TABS.filter((tab) => tab.group === g.id).map((tab) => item({ ...tab, text: ar ? tab.label.ar : tab.label.en }))}
              </div>
            ))}
          </nav>
          <div className={s.sideFoot}>
            <nav className={s.nav} aria-label={L('App', 'التطبيق')}>
              {item({ id: 'settings', icon: <Settings />, activeIcon: <Settings filled />, text: L('Settings', 'الإعدادات') })}
            </nav>
            <Button appearance="subtle" className={s.collapse} icon={<CollapseIcon />} onClick={() => setCollapsed(!collapsed)} aria-expanded={!collapsed}>
              <span className={collapsed ? s.hidden : undefined}>{collapsed ? L('Expand', 'توسيع') : L('Collapse', 'طي')}</span>
            </Button>
          </div>
        </aside>

        <main className={s.main}>
          {error && (
            <MessageBar intent="error">
              <MessageBarBody>{error}</MessageBarBody>
            </MessageBar>
          )}
          <Outlet />
          {next && (
            <div className={s.footer}>
              <Button appearance="primary" icon={<NextIcon />} iconPosition="after" onClick={() => navigate(`/${next.id}`)}>
                {ar ? `التالي: ${next.label.ar}` : `Next: ${next.label.en}`}
              </Button>
            </div>
          )}
        </main>
        <AiPanel />
      </div>
    </AiProvider>
  );
}
