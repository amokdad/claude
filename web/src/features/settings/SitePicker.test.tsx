import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { SitePicker } from './SitePicker';
import type { EnvironmentView } from './settingsApi';

const env: EnvironmentView = {
  name: 'dev', displayName: 'Development', stage: 'dev', hasSecret: true, source: 'settings',
  editable: true, isConfigured: true, isDefault: true,
};

describe('SitePicker', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('lists sites and saves the chosen one', async () => {
    const calls: { method: string; url: string; body?: unknown }[] = [];
    vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
      const method = init?.method ?? 'GET';
      calls.push({ method, url, body: init?.body ? JSON.parse(String(init.body)) : undefined });
      const body = method === 'GET' ? [{ id: 'site-1', name: 'adv-dev2', model: 'enhanced' }] : { ...env, powerPagesSiteId: 'site-1', powerPagesSiteName: 'adv-dev2' };
      return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } });
    }));
    const onChanged = vi.fn();
    render(<FluentProvider theme={webLightTheme}><SitePicker env={env} lang="en" onChanged={onChanged} /></FluentProvider>);

    // Sites load on their own; with none chosen, Deploy would skip the portal, so say so.
    expect(await screen.findByText('No site chosen: portal pages and forms are not published.')).toBeInTheDocument();
    const select = screen.getByRole('combobox', { name: 'Power Pages site for dev' });
    expect(screen.getByRole('option', { name: 'adv-dev2' })).toBeInTheDocument();
    fireEvent.change(select, { target: { value: 'site-1' } });

    await waitFor(() => expect(onChanged).toHaveBeenCalled());
    const put = calls.find((c) => c.method === 'PUT');
    expect(put?.url).toContain('/environments/dev/site');
    expect(put?.body).toEqual({ siteId: 'site-1', siteName: 'adv-dev2' });
  });
});
