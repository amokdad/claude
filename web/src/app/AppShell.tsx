import { useState } from 'react';
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router';
import { Badge, Button, makeStyles, MessageBar, MessageBarBody, mergeClasses, Text, tokens, ToggleButton } from '@fluentui/react-components';
import { ArrowLeftRegular, ArrowRightRegular, LocalLanguageRegular, SettingsRegular } from '@fluentui/react-icons';
import { TABS } from './tabs';
import { ServiceBar } from './ServiceBar';
import { useDefinition } from '@/state/DefinitionContext';
import { t } from '@/shared/i18n';

const useStyles = makeStyles({
  root: { display: 'grid', gridTemplateColumns: '200px 1fr', gridTemplateRows: '56px 1fr', height: '100vh' },
  header: {
    gridColumn: '1 / -1',
    display: 'flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalM,
    padding: `0 ${tokens.spacingHorizontalL}`,
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    background: tokens.colorNeutralBackground1,
  },
  spacer: { flex: 1 },
  rail: {
    display: 'flex',
    flexDirection: 'column',
    gap: '2px',
    padding: tokens.spacingVerticalS,
    borderRight: `1px solid ${tokens.colorNeutralStroke2}`,
    background: tokens.colorNeutralBackground2,
  },
  link: {
    display: 'flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalS,
    padding: `${tokens.spacingVerticalS} ${tokens.spacingHorizontalM}`,
    borderRadius: tokens.borderRadiusMedium,
    color: tokens.colorNeutralForeground2,
    textDecoration: 'none',
    fontSize: tokens.fontSizeBase300,
    ':hover': { background: tokens.colorNeutralBackground2Hover },
  },
  active: { background: tokens.colorBrandBackground2, color: tokens.colorBrandForeground1, fontWeight: tokens.fontWeightSemibold },
  num: { width: '18px', fontSize: tokens.fontSizeBase100, color: tokens.colorNeutralForeground3 },
  main: { overflow: 'auto', padding: tokens.spacingHorizontalL, display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalM },
  footer: { display: 'flex', justifyContent: 'flex-end', marginTop: 'auto' },
});

export function AppShell() {
  const s = useStyles();
  const { definition, lang, setLang, dirty, source } = useDefinition();
  const location = useLocation();
  const navigate = useNavigate();
  const [error, setError] = useState<string>();
  const current = TABS.findIndex((tab) => location.pathname.startsWith(`/${tab.id}`));
  const next = current >= 0 && current < TABS.length - 1 ? TABS[current + 1] : undefined;
  const NextIcon = lang === 'ar' ? ArrowLeftRegular : ArrowRightRegular;

  return (
    <div className={s.root}>
      <header className={s.header}>
        <Text weight="semibold" size={400}>
          {lang === 'ar' ? 'مصمم الخدمات' : 'Visual Service Designer'}
        </Text>
        <Text>·</Text>
        <Text>{t(definition.metadata.name, lang)}</Text>
        <Badge appearance="tint">v{definition.versioning.version}</Badge>
        <Badge appearance="outline" color={definition.versioning.status === 'published' ? 'success' : 'informative'}>
          {definition.versioning.status}
        </Badge>
        {dirty && <Badge color="warning">unsaved</Badge>}
        <span className={s.spacer} />
        <ServiceBar onError={setError} />
        <Text size={200}>{source === 'api' ? 'API' : 'offline sample'}</Text>
        <Button
          appearance={location.pathname.startsWith('/settings') ? 'primary' : 'subtle'}
          icon={<SettingsRegular />}
          onClick={() => navigate('/settings')}
          aria-label={lang === 'ar' ? 'الإعدادات' : 'Settings'}
        >
          {lang === 'ar' ? 'الإعدادات' : 'Settings'}
        </Button>
        <ToggleButton
          icon={<LocalLanguageRegular />}
          checked={lang === 'ar'}
          onClick={() => setLang(lang === 'ar' ? 'en' : 'ar')}
          aria-label="Toggle language"
        >
          {lang === 'ar' ? 'English' : 'العربية'}
        </ToggleButton>
      </header>

      <nav className={s.rail} aria-label="Designer sections">
        {TABS.map((tab, i) => (
          <NavLink key={tab.id} to={`/${tab.id}`} className={({ isActive }) => mergeClasses(s.link, isActive && s.active)}>
            <span className={s.num}>{i + 1}</span>
            {tab.icon}
            {lang === 'ar' ? tab.label.ar : tab.label.en}
          </NavLink>
        ))}
      </nav>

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
              {lang === 'ar' ? `التالي: ${next.label.ar}` : `Next: ${next.label.en}`}
            </Button>
          </div>
        )}
      </main>
    </div>
  );
}
