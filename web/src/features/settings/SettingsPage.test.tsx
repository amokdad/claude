import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { SettingsPage } from './SettingsPage';
import { renderWithDefinition } from '@/features/data/renderWithDefinition';
import type { EnvironmentView } from './settingsApi';

const sample: EnvironmentView = {
  name: 'sample', displayName: 'Sample (offline)', stage: 'dev', hasSecret: false, source: 'sample',
  editable: false, isConfigured: true, isDefault: false,
};

function fakeApi() {
  let saved: EnvironmentView[] = [];
  const calls: { method: string; url: string; body?: unknown }[] = [];
  const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    const method = init?.method ?? 'GET';
    const body = init?.body ? JSON.parse(String(init.body)) : undefined;
    calls.push({ method, url, body });
    if (url.endsWith('/environments') && method === 'GET') return json([...saved, sample]);
    if (url.endsWith('/environments') && method === 'POST') {
      if (!body.clientSecret) return json({ title: 'Validation', errors: { clientSecret: ['Enter the client secret.'] } }, 400);
      const view: EnvironmentView = {
        name: body.name, displayName: body.displayName || body.name, url: body.url, tenantId: body.tenantId, clientId: body.clientId,
        hasSecret: true, clientSecretMask: '••••••••', source: 'settings', editable: true, isConfigured: true, isDefault: true,
      };
      saved = [view];
      return json(view, 201);
    }
    if (url.endsWith('/test')) return json({ ok: true, message: 'Connected.', organizationId: 'org-1' });
    if (method === 'DELETE') {
      saved = [];
      return new Response(null, { status: 204 });
    }
    return json({}, 404);
  });
  return { fetchMock, calls };
}

describe('SettingsPage', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('adds, tests and deletes an environment without showing the secret', async () => {
    const { fetchMock, calls } = fakeApi();
    vi.stubGlobal('fetch', fetchMock);
    renderWithDefinition(<SettingsPage />);
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Settings');
    await screen.findByText('Sample (offline)');

    fireEvent.click(screen.getByRole('button', { name: 'Add environment' }));
    const form = screen.getByRole('group', { name: 'New environment' });
    const field = (label: RegExp) => within(form).getByLabelText(label);
    fireEvent.change(field(/^Name/), { target: { value: 'dev' } });
    fireEvent.change(field(/Environment URL/), { target: { value: 'https://org.crm.dynamics.com' } });
    fireEvent.change(field(/Client \(application\) ID/), { target: { value: 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee' } });

    // Missing secret is reported on the field.
    fireEvent.click(within(form).getByRole('button', { name: 'Save' }));
    expect(await within(form).findByText('Enter the client secret.')).toBeInTheDocument();

    fireEvent.change(field(/Client secret/), { target: { value: 'top-secret' } });
    fireEvent.click(within(form).getByRole('button', { name: 'Test connection' }));
    expect(await within(form).findByText(/Connected\./)).toBeInTheDocument();
    expect(calls.find((c) => c.url.endsWith('/test'))?.body).toMatchObject({ url: 'https://org.crm.dynamics.com', clientSecret: 'top-secret' });

    fireEvent.click(within(form).getByRole('button', { name: 'Save' }));
    const list = await screen.findByRole('list', { name: 'Dataverse environments' });
    await within(list).findByText(/secret ••••••••/);
    expect(screen.queryByText(/top-secret/)).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Delete dev' }));
    fireEvent.click(screen.getByRole('button', { name: 'Confirm delete dev' }));
    await waitFor(() => expect(screen.queryByText(/secret ••••••••/)).not.toBeInTheDocument());
  });

  it('warns when the API is not reachable', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => Promise.reject(new Error('offline'))));
    renderWithDefinition(<SettingsPage />);
    expect(await screen.findByText(/API is not reachable/)).toBeInTheDocument();
  });
});
