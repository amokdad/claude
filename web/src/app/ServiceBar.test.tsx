import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { routes } from './routes';
import { DefinitionProvider } from '@/state/DefinitionContext';
import { blankService, toServiceId } from '@/state/newService';
import type { ServiceDefinition } from '@/generated/serviceDefinition';

function fakeApi(initial: ServiceDefinition[] = []) {
  const stored = new Map(initial.map((d) => [d.metadata.id, d]));
  const puts: ServiceDefinition[] = [];
  const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    const method = init?.method ?? 'GET';
    if (url.endsWith('/api/services') && method === 'GET')
      return json([...stored.values()].map((d) => ({ key: d.metadata.id, code: d.metadata.code, name: d.metadata.name, versions: [] })));
    const m = url.match(/\/api\/services\/([^/]+)(\/versions\/[^/]+)?$/);
    if (m && method === 'PUT') {
      const d = JSON.parse(String(init!.body)) as ServiceDefinition;
      puts.push(d);
      stored.set(d.metadata.id, d);
      return json({ key: d.metadata.id, version: d.versioning.version, status: 'Draft', issues: [] });
    }
    if (m && method === 'GET') return stored.has(m[1]) ? json(stored.get(m[1])) : json({}, 404);
    return json([], 200);
  });
  return { fetchMock, puts };
}

function renderApp() {
  const router = createMemoryRouter(routes, { initialEntries: ['/journey'] });
  return render(
    <DefinitionProvider>
      <FluentProvider theme={webLightTheme}>
        <RouterProvider router={router} />
      </FluentProvider>
    </DefinitionProvider>,
  );
}

describe('service bar', () => {
  beforeEach(() => localStorage.clear());
  afterEach(() => vi.unstubAllGlobals());

  it('derives ids and builds a valid blank service', () => {
    expect(toServiceId('Contact Us')).toBe('contactUs');
    expect(toServiceId('  ')).toBe('newService');
    const d = blankService({ id: 'contactUs', code: 'CONTACT', nameEn: 'Contact Us' });
    expect(d.journey.startStepId).toBe('submit');
    expect(d.journey.transitions).toHaveLength(1);
    expect(d.metadata.name.ar).toBe('Contact Us');
  });

  it('offers to create the first service when the API has none, then saves it', async () => {
    const { fetchMock, puts } = fakeApi();
    vi.stubGlobal('fetch', fetchMock);
    renderApp();
    // Wait for the New service dialog itself (the guided pages render more around it), then work inside it.
    const dialog = await screen.findByRole('dialog', { name: 'New service' }, { timeout: 5000 });
    fireEvent.change(within(dialog).getByLabelText(/Name \(English\)/), { target: { value: 'Contact Us' } });
    fireEvent.click(await within(dialog).findByRole('button', { name: 'Create' }));
    await waitFor(() => expect(dialog).not.toBeInTheDocument());
    expect(puts[0].metadata.id).toBe('contactUs');
    expect(localStorage.getItem('vsd.service')).toBe('contactUs');
    expect(await screen.findByRole('option', { name: 'Contact Us' })).toBeInTheDocument();
  });

  it('opens the last used service and saves edits', async () => {
    const a = blankService({ id: 'alpha', code: 'A', nameEn: 'Alpha' });
    const b = blankService({ id: 'beta', code: 'B', nameEn: 'Beta' });
    localStorage.setItem('vsd.service', 'beta');
    const { fetchMock, puts } = fakeApi([a, b]);
    vi.stubGlobal('fetch', fetchMock);
    renderApp();
    await waitFor(() => expect((screen.getByRole('combobox', { name: 'Service' }) as HTMLSelectElement).value).toBe('beta'));
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText(/Saved v1\.0\.0/)).toBeInTheDocument();
    expect(puts.at(-1)?.metadata.id).toBe('beta');
  });
});
