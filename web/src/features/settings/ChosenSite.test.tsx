import { render, screen } from '@testing-library/react';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { ChosenSite } from './ChosenSite';
import type { EnvironmentView } from './settingsApi';

const base = { stage: 'dev', hasSecret: true, editable: true, isConfigured: true, isDefault: false } as const;
const envs: EnvironmentView[] = [
  { ...base, name: 'Dev', displayName: 'Dev', source: 'settings', powerPagesSiteId: 'site-1', powerPagesSiteName: 'adv-dev2' },
  { ...base, name: 'Uat', displayName: 'UAT', source: 'config' },
  { ...base, name: 'sample', displayName: 'Sample', source: 'sample' },
];

describe('ChosenSite', () => {
  beforeEach(() => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify(envs), { status: 200, headers: { 'Content-Type': 'application/json' } })));
  });
  afterEach(() => vi.unstubAllGlobals());

  const show = (environment?: string) =>
    render(<FluentProvider theme={webLightTheme}><ChosenSite environment={environment} lang="en" /></FluentProvider>);

  it('shows the site of one environment with a link to change it in Settings', async () => {
    show('dev');
    expect(await screen.findByText('adv-dev2')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Change' })).toHaveAttribute('href', '/settings');
    expect(screen.queryByText(/No Power Pages site is chosen/)).not.toBeInTheDocument();
  });

  it('warns for every connected environment without a site', async () => {
    show();
    expect(await screen.findByText(/No Power Pages site is chosen for UAT/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Choose the site in Settings' })).toHaveAttribute('href', '/settings');
    expect(screen.queryByText(/Sample/)).not.toBeInTheDocument();
  });
});
