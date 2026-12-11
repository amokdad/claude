import { render, screen } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { routes } from './routes';
import { DefinitionProvider, bundledSample } from '@/state/DefinitionContext';
import { TABS } from './tabs';

function renderAt(path: string) {
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  return render(
    <DefinitionProvider initial={bundledSample}>
      <FluentProvider theme={webLightTheme}>
        <RouterProvider router={router} />
      </FluentProvider>
    </DefinitionProvider>,
  );
}

describe('App shell', () => {
  it('shows all eight mockup tabs in order', () => {
    renderAt('/forms');
    const nav = screen.getByRole('navigation', { name: 'Designer sections' });
    const labels = Array.from(nav.querySelectorAll('a')).map((a) => a.textContent?.replace(/^\d+/, ''));
    expect(labels).toEqual(TABS.map((t) => t.label.en));
  });

  it.each(TABS.filter((t) => t.id !== 'journey'))('renders the $id tab', (tab) => {
    renderAt(`/${tab.id}`);
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(tab.label.en);
  });

  it('keeps Settings and the theme switch in the shell', () => {
    renderAt('/journey');
    expect(screen.getByRole('navigation', { name: 'App' })).toHaveTextContent('Settings');
    expect(screen.getByRole('button', { name: 'Dark theme' })).toBeInTheDocument();
  });

  it('redirects / to journey', () => {
    renderAt('/');
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Journey');
  });
});
