import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { DefinitionProvider, bundledSample } from '@/state/DefinitionContext';
import { SimulatePage } from './SimulatePage';
import fixture from './__fixtures__/sample-run.json';

class RO {
  observe() {}
  unobserve() {}
  disconnect() {}
}

function renderPage() {
  return render(
    <DefinitionProvider initial={bundledSample}>
      <FluentProvider theme={webLightTheme}>
        <SimulatePage />
      </FluentProvider>
    </DefinitionProvider>,
  );
}

describe('SimulatePage', () => {
  beforeEach(() => {
    globalThis.ResizeObserver ??= RO as unknown as typeof ResizeObserver;
  });
  afterEach(() => vi.restoreAllMocks());

  it('shows the sample inputs derived from the rules', () => {
    renderPage();
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Simulate');
    expect(screen.getByText('Has the premises changed?')).toBeInTheDocument();
    expect(screen.getByText('applicant · account · region')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Run simulation/ })).toBeEnabled();
  });

  it('posts the definition and renders the trace', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(JSON.stringify(fixture), { status: 200 }));
    renderPage();
    fireEvent.click(screen.getByRole('button', { name: /Run simulation/ }));
    await screen.findByText(/Path taken · 18 steps/);

    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toBe('/api/simulations/run');
    const body = JSON.parse(init.body as string);
    expect(body.definition.metadata.id).toBe('tradeLicenseRenewal');
    expect(body.input.data.applicant.name).toBe('Mariam Haddad');

    expect(screen.getByText('Loop-back from a parallel branch: the other branches are cancelled.')).toBeInTheDocument();
    expect(screen.getAllByText(/Back to Omar Saleh/).length).toBeGreaterThan(0);
    expect(screen.getByTestId('sim-path-map')).toBeInTheDocument();

    // Rule details expand on demand.
    fireEvent.click(screen.getAllByRole('button', { name: /Rules \(1\)/ })[0]);
    expect(screen.getAllByText(/form\.license\.status \(active\) in/).length).toBeGreaterThan(0);
  });

  it('explains how to start the API when the call fails', async () => {
    vi.spyOn(globalThis, 'fetch').mockRejectedValue(new TypeError('Failed to fetch'));
    renderPage();
    fireEvent.click(screen.getByRole('button', { name: /Run simulation/ }));
    await waitFor(() => expect(screen.getByText(/Failed to fetch/)).toBeInTheDocument());
    expect(screen.getByText(/dotnet run --project src\/Vsd.Api/)).toBeInTheDocument();
  });
});
