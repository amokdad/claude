import { fireEvent, render, screen, within } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { routes } from './routes';
import { DefinitionProvider, bundledSample } from '@/state/DefinitionContext';
import { TABS } from './tabs';
import { WIZARD } from '@/features/guide/steps';

function renderAt(path: string) {
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(
    <DefinitionProvider initial={bundledSample}>
      <FluentProvider theme={webLightTheme}>
        <RouterProvider router={router} />
      </FluentProvider>
    </DefinitionProvider>,
  );
  return router;
}

beforeEach(() => localStorage.clear());

describe('App shell', () => {
  it('lists the guided steps in order in the sidebar', () => {
    renderAt('/forms');
    const nav = screen.getByRole('navigation', { name: 'Designer sections' });
    const links = Array.from(nav.querySelectorAll('a')).map((a) => a.getAttribute('href'));
    expect(links).toEqual(['/guide', ...WIZARD.map((s) => `/${s.route}`)]);
  });

  it('shows the plain eight tabs when guided mode is off', () => {
    renderAt('/forms');
    fireEvent.click(screen.getByRole('switch', { name: 'Guided' }));
    const nav = screen.getByRole('navigation', { name: 'Designer sections' });
    const labels = Array.from(nav.querySelectorAll('a')).map((a) => a.textContent);
    expect(labels).toEqual(TABS.map((t) => t.label.en));
    expect(screen.queryByTestId('guide-step-bar')).not.toBeInTheDocument();
  });

  it.each(TABS.filter((t) => t.id !== 'journey'))('renders the $id tab', (tab) => {
    renderAt(`/${tab.id}`);
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(tab.label.en);
  });

  it.each(['basics', 'statuses', 'channels'])('renders the %s wizard page with its step bar', (route) => {
    renderAt(`/${route}`);
    const step = WIZARD.findIndex((s) => s.route === route);
    expect(screen.getByTestId('guide-step-bar')).toHaveTextContent(`Step ${step + 1} of ${WIZARD.length}`);
  });

  it('keeps Settings and the theme switch in the shell', () => {
    renderAt('/journey');
    expect(screen.getByRole('navigation', { name: 'App' })).toHaveTextContent('Settings');
    expect(screen.getByRole('button', { name: 'Dark theme' })).toBeInTheDocument();
  });

  it('opens the overview at /', () => {
    renderAt('/');
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Trade License Renewal');
    expect(screen.getByTestId('guide-card-basics')).toBeInTheDocument();
  });

  it('moves along the wizard with Next and Back', async () => {
    const router = renderAt('/org');
    const footer = screen.getAllByRole('navigation', { name: 'Service setup' }).at(-1)!;
    fireEvent.click(within(footer).getByRole('button', { name: /Next: Data/ }));
    expect(router.state.location.pathname).toBe('/data');
    const back = screen.getAllByRole('navigation', { name: 'Service setup' }).at(-1)!;
    fireEvent.click(within(back).getByRole('button', { name: /Back: Org and roles/ }));
    expect(router.state.location.pathname).toBe('/org');
  });
});
