import type { ReactElement } from 'react';
import { render } from '@testing-library/react';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { DefinitionProvider, bundledSample } from '@/state/DefinitionContext';

/** Test helper: renders a tab inside the definition provider and Fluent theme. */
export function renderWithDefinition(ui: ReactElement) {
  return render(
    <DefinitionProvider initial={structuredClone(bundledSample)}>
      <FluentProvider theme={webLightTheme}>{ui}</FluentProvider>
    </DefinitionProvider>,
  );
}
