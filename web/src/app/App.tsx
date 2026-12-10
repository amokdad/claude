import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { createBrowserRouter, RouterProvider } from 'react-router';
import { useEffect } from 'react';
import { routes } from './routes';
import { DefinitionProvider, useDefinition } from '@/state/DefinitionContext';
import { dirFor } from '@/shared/i18n';

const router = createBrowserRouter(routes);

function Themed() {
  const { lang } = useDefinition();
  const dir = dirFor(lang);
  useEffect(() => {
    document.documentElement.dir = dir;
    document.documentElement.lang = lang;
  }, [dir, lang]);
  return (
    <FluentProvider theme={webLightTheme} dir={dir} style={{ height: '100%' }}>
      <RouterProvider router={router} />
    </FluentProvider>
  );
}

export function App() {
  return (
    <DefinitionProvider>
      <Themed />
    </DefinitionProvider>
  );
}
