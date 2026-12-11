import { createContext, useContext } from 'react';
import { createDarkTheme, createLightTheme, type BrandVariants, type Theme } from '@fluentui/react-components';

/**
 * Brand ramp for the designer: a confident cobalt, generated around #2457D6 (step 80, the
 * primary). Fluent derives every brand token (buttons, links, focus, selection) from it.
 */
export const brand: BrandVariants = {
  10: '#03081A',
  20: '#08132F',
  30: '#0C1D4A',
  40: '#102864',
  50: '#14337E',
  60: '#183E98',
  70: '#1D4AB3',
  80: '#2457D6',
  90: '#3E69DC',
  100: '#567BE1',
  110: '#6D8EE6',
  120: '#85A1EB',
  130: '#9DB4EF',
  140: '#B6C8F4',
  150: '#CFDBF8',
  160: '#E8EEFC',
};

const shared: Partial<Theme> = {
  fontFamilyBase:
    "'Segoe UI Variable Text', 'Segoe UI', 'Segoe UI Web (West European)', -apple-system, BlinkMacSystemFont, Roboto, 'Helvetica Neue', 'Noto Sans Arabic', sans-serif",
  borderRadiusMedium: '6px',
  borderRadiusLarge: '10px',
  borderRadiusXLarge: '14px',
};

export const lightTheme: Theme = {
  ...createLightTheme(brand),
  ...shared,
  // App canvas sits one step darker than cards so surfaces read as layers.
  colorNeutralBackground3: '#F3F4F7',
  colorNeutralStroke2: '#E3E5EA',
};

const dark = createDarkTheme(brand);
export const darkTheme: Theme = {
  ...dark,
  ...shared,
  // Fluent's guidance for dark brand themes: lift brand text so it reads on dark surfaces.
  colorBrandForeground1: brand[110],
  colorBrandForeground2: brand[120],
  colorBrandForegroundLink: brand[120],
  colorNeutralBackground3: '#121318',
};

export type ThemeMode = 'light' | 'dark';

export const themeFor = (mode: ThemeMode): Theme => (mode === 'dark' ? darkTheme : lightTheme);

/** Current colour mode. Defaults to light so pages rendered without the app shell still work. */
export const ThemeModeContext = createContext<{ mode: ThemeMode; setMode: (mode: ThemeMode) => void }>({
  mode: 'light',
  setMode: () => {},
});

export const useThemeMode = () => useContext(ThemeModeContext);

const KEY = 'vsd.theme';

export function initialThemeMode(): ThemeMode {
  try {
    const saved = localStorage.getItem(KEY);
    if (saved === 'light' || saved === 'dark') return saved;
    return window.matchMedia?.('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
  } catch {
    return 'light';
  }
}

export function saveThemeMode(mode: ThemeMode) {
  try {
    localStorage.setItem(KEY, mode);
  } catch {
    /* private mode: keep it for this session only */
  }
}
