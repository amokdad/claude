import { FluentProvider } from '@fluentui/react-components';
import { createBrowserRouter, RouterProvider } from 'react-router';
import { useEffect, useMemo, useState } from 'react';
import { routes } from './routes';
import { DefinitionProvider, useDefinition } from '@/state/DefinitionContext';
import { dirFor } from '@/shared/i18n';
import { initialThemeMode, saveThemeMode, themeFor, ThemeModeContext, type ThemeMode } from '@/shared/theme';

const router = createBrowserRouter(routes);

function Themed() {
  const { lang } = useDefinition();
  const dir = dirFor(lang);
  const [mode, setModeState] = useState<ThemeMode>(initialThemeMode);
  const modeValue = useMemo(
    () => ({
      mode,
      setMode: (m: ThemeMode) => {
        setModeState(m);
        saveThemeMode(m);
      },
    }),
    [mode],
  );
  useEffect(() => {
    document.documentElement.dir = dir;
    document.documentElement.lang = lang;
  }, [dir, lang]);
  useEffect(() => {
    document.documentElement.style.colorScheme = mode;
    document.documentElement.dataset.theme = mode;
  }, [mode]);
  return (
    <ThemeModeContext.Provider value={modeValue}>
      <FluentProvider theme={themeFor(mode)} dir={dir} style={{ height: '100%' }}>
        <RouterProvider router={router} />
      </FluentProvider>
    </ThemeModeContext.Provider>
  );
}

export function App() {
  return (
    <DefinitionProvider>
      <Themed />
    </DefinitionProvider>
  );
}
