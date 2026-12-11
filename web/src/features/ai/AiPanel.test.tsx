import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { routes } from '@/app/routes';
import { DefinitionProvider } from '@/state/DefinitionContext';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import sample from '@samples/trade-license-renewal.json';

const base = sample as unknown as ServiceDefinition;
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });

/** Fake API: one stored service, AI on or off, and a scripted /api/ai/assist answer. */
function fakeApi({ aiEnabled = true, stored = [base] as ServiceDefinition[] } = {}) {
  const services = new Map(stored.map((d) => [d.metadata.id, d]));
  const puts: ServiceDefinition[] = [];
  const assists: { definition: ServiceDefinition; page?: string; prompt: string }[] = [];
  let settings = { configured: false, enabled: true, endpoint: null as string | null, deployment: null as string | null, apiVersion: '2024-10-21', hasKey: false, keyMask: null as string | null, keyUnreadable: false, source: 'settings', editable: true };
  const settingsPuts: Record<string, unknown>[] = [];
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    const method = init?.method ?? 'GET';
    const body = init?.body ? JSON.parse(String(init.body)) : undefined;
    if (url.endsWith('/api/ai/status')) return json({ enabled: aiEnabled });
    if (url.endsWith('/api/settings/ai') && method === 'GET') return json(settings);
    if (url.endsWith('/api/settings/ai') && method === 'PUT') {
      settingsPuts.push(body);
      settings = { ...settings, configured: true, endpoint: body.endpoint, deployment: body.deployment, hasKey: true, keyMask: '••••••••' };
      aiEnabled = true;
      return json(settings);
    }
    if (url.endsWith('/api/settings/ai/test')) return json({ ok: true, message: "Connected to deployment 'gpt-4.1'." });
    if (url.endsWith('/api/ai/assist')) {
      assists.push(body);
      const def = structuredClone(body.definition) as ServiceDefinition;
      def.journey.steps.push({ id: 'managerApproval', type: 'task', name: { en: 'Manager approval', ar: 'موافقة المدير' }, channel: 'backoffice' } as ServiceDefinition['journey']['steps'][number]);
      return json({
        summary: 'Added a manager approval step.',
        changes: [{ op: 'add', path: '/journey/steps/-', after: { id: 'managerApproval' } }],
        definition: def,
        canApply: true,
        issues: [{ severity: 'warning', source: 'semantic', path: 'journey.steps[managerApproval]', message: 'Step has no outgoing transition.' }],
        attempts: 1,
      });
    }
    if (url.endsWith('/api/services') && method === 'GET')
      return json([...services.values()].map((d) => ({ key: d.metadata.id, code: d.metadata.code, name: d.metadata.name, versions: [] })));
    const m = url.match(/\/api\/services\/([^/]+)(\/versions\/[^/]+)?$/);
    if (m && method === 'PUT') {
      puts.push(body);
      services.set(body.metadata.id, body);
      return json({ issues: [] });
    }
    if (m && method === 'GET') return services.has(m[1]) ? json(services.get(m[1])) : json({}, 404);
    return json([]);
  });
  return { fetchMock, puts, assists, settingsPuts };
}

function renderApp(path = '/journey') {
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  return render(
    <DefinitionProvider>
      <FluentProvider theme={webLightTheme}>
        <RouterProvider router={router} />
      </FluentProvider>
    </DefinitionProvider>,
  );
}

describe('AI assistant', () => {
  beforeEach(() => localStorage.clear());
  afterEach(() => vi.unstubAllGlobals());

  it('stays hidden when AI is not configured', async () => {
    const { fetchMock } = fakeApi({ aiEnabled: false });
    vi.stubGlobal('fetch', fetchMock);
    renderApp();
    await waitFor(() => expect(fetchMock).toHaveBeenCalledWith(expect.stringContaining('/api/ai/status'), expect.anything()));
    expect(screen.queryByRole('button', { name: /Ask AI/ })).toBeNull();
  });

  it('previews a change, applies it only on Apply, then it saves', async () => {
    const { fetchMock, puts, assists } = fakeApi();
    vi.stubGlobal('fetch', fetchMock);
    renderApp('/journey');

    fireEvent.click(await screen.findByRole('button', { name: /Ask AI/ }));
    const panel = await screen.findByRole('dialog');
    fireEvent.change(within(panel).getByRole('textbox'), { target: { value: 'Add a manager approval after review' } });
    fireEvent.click(within(panel).getByRole('button', { name: 'Send' }));

    expect(await within(panel).findByText('Added a manager approval step.')).toBeTruthy();
    expect(assists[0].page).toBe('journey');
    expect(within(panel).getByText('Manager approval')).toBeTruthy();
    expect(within(panel).getByText('Step has no outgoing transition.')).toBeTruthy();

    // Nothing applied yet: saving now would send the original.
    fireEvent.click(within(panel).getByRole('button', { name: /Apply changes/ }));
    expect(await within(panel).findByText(/Applied/)).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(puts).toHaveLength(1));
    expect(puts[0].journey.steps.some((s) => s.id === 'managerApproval')).toBe(true);
  });

  it('discard leaves the service untouched', async () => {
    const { fetchMock, puts } = fakeApi();
    vi.stubGlobal('fetch', fetchMock);
    renderApp('/forms');
    fireEvent.click(await screen.findByRole('button', { name: /Ask AI/ }));
    const panel = await screen.findByRole('dialog');
    fireEvent.change(within(panel).getByRole('textbox'), { target: { value: 'x' } });
    fireEvent.click(within(panel).getByRole('button', { name: 'Send' }));
    fireEvent.click(await within(panel).findByRole('button', { name: /Discard/ }));
    expect(within(panel).queryByRole('button', { name: /Apply changes/ })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(puts).toHaveLength(1));
    expect(puts[0].journey.steps.some((s) => s.id === 'managerApproval')).toBe(false);
  });

  it('settings save the Azure OpenAI connection without showing the key', async () => {
    const { fetchMock, settingsPuts } = fakeApi({ aiEnabled: false });
    vi.stubGlobal('fetch', fetchMock);
    renderApp('/settings');
    const card = await screen.findByRole('group', { name: /AI assistant \(Azure OpenAI\)/ }).catch(() => screen.findByLabelText(/AI assistant \(Azure OpenAI\)/));
    fireEvent.change(within(card).getByLabelText(/Endpoint URL/), { target: { value: 'https://r.openai.azure.com' } });
    fireEvent.change(within(card).getByLabelText(/Deployment/), { target: { value: 'gpt-4.1' } });
    fireEvent.change(within(card).getByLabelText(/API key/), { target: { value: 'plain-key' } });
    fireEvent.click(within(card).getByRole('button', { name: 'Test connection' }));
    expect(await within(card).findByText(/Connected to deployment/)).toBeTruthy();
    fireEvent.click(within(card).getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(settingsPuts).toHaveLength(1));
    expect(settingsPuts[0]).toMatchObject({ endpoint: 'https://r.openai.azure.com', deployment: 'gpt-4.1', apiKey: 'plain-key' });
    await waitFor(() => expect((within(card).getByLabelText(/API key/) as HTMLInputElement).value).toBe(''));
    expect(await screen.findByRole('button', { name: /Ask AI/ })).toBeTruthy();
  });

  it('new service with a description drafts it with AI', async () => {
    const { fetchMock, assists } = fakeApi();
    vi.stubGlobal('fetch', fetchMock);
    renderApp('/journey');
    await screen.findByRole('button', { name: /Ask AI/ });
    fireEvent.click(screen.getByRole('button', { name: /New service/ }));
    const dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByLabelText(/Name \(English\)/), { target: { value: 'Building Permit' } });
    fireEvent.change(within(dialog).getByLabelText(/Describe the service/), { target: { value: 'Citizens apply for a permit.' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Create' }));

    await waitFor(() => expect(assists).toHaveLength(1));
    expect(assists[0].page).toBe('new');
    expect(assists[0].definition.metadata.id).toBe('buildingPermit');
    expect(assists[0].prompt).toContain('Citizens apply for a permit.');
  });
});
