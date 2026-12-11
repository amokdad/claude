import { fireEvent, render, screen } from '@testing-library/react';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { DefinitionProvider, bundledSample } from '@/state/DefinitionContext';
import { DeployPage } from './DeployPage';
import type { PlanResponse } from './deployApi';

const plan: PlanResponse = {
  jobId: 'p1',
  fingerprint: 'f',
  plan: {
    serviceKey: 'tradeLicenseRenewal',
    version: '1.2.0',
    environment: 'Dev (simulated)',
    liveStateRead: true,
    changes: [
      { action: 'Create', target: 'dataverse', kind: 'table', key: 'vsd_licenserenewal', displayName: 'License renewal', changes: [] },
      { action: 'Update', target: 'dataverse', kind: 'column', key: 'vsd_violation.vsd_code', displayName: 'Code', changes: [{ property: 'maxLength', from: '400', to: '50' }] },
    ],
    warnings: [{ severity: 'Warning', code: 'drift', kind: 'column', key: 'vsd_violation.vsd_code', message: 'column was changed in Dev after the last deploy' }],
    summary: { create: 1, update: 1, delete: 0, unchanged: 0, retained: 0, warnings: 1, blocking: 0, drifted: 1, hasChanges: true },
    canDeploy: true,
    requiresAcknowledgement: true,
  },
};

function mockFetch() {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string) => {
      const body = url.includes('/plan')
        ? plan
        : url.startsWith('/api/environments')
          ? [{ key: 'dev', name: 'Dev (simulated)', kind: 'simulated', isProtected: false }]
          : url.includes('/versions')
            ? [{ version: '1.2.0', status: 'Draft', nextStatuses: [], liveIn: [], editable: true, isCurrent: false }]
            : [];
      return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } });
    }),
  );
}

describe('DeployPage', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('shows the plan and only enables deploy after warnings are acknowledged', async () => {
    mockFetch();
    render(
      <DefinitionProvider initial={bundledSample}>
        <FluentProvider theme={webLightTheme}>
          <DeployPage />
        </FluentProvider>
      </DefinitionProvider>,
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Run plan' }));
    expect(await screen.findByText(/column was changed in Dev/)).toBeInTheDocument();
    expect(screen.getByText(/~ column vsd_violation.vsd_code · maxLength/)).toBeInTheDocument();

    expect(screen.getByText(/No Dataverse environment is connected/)).toBeInTheDocument();
    const deploy = screen.getByRole('button', { name: /Run simulated deploy on Dev/ });
    expect(deploy).toBeDisabled();
    fireEvent.click(screen.getByLabelText('I reviewed these warnings'));
    expect(deploy).toBeEnabled();
  });

  it('picks a connected Dataverse environment over the simulations', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) => {
        const body = url.startsWith('/api/environments')
          ? [
              { key: 'dev', name: 'Dev (simulated)', kind: 'simulated', isProtected: false },
              { key: 'dv-dev', name: 'Dataverse: Development', kind: 'dataverse', isProtected: false },
            ]
          : url.includes('/versions')
            ? [{ version: '1.2.0', status: 'Draft', nextStatuses: [], liveIn: [], editable: true, isCurrent: false }]
            : [];
        return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } });
      }),
    );
    render(
      <DefinitionProvider initial={bundledSample}>
        <FluentProvider theme={webLightTheme}>
          <DeployPage />
        </FluentProvider>
      </DefinitionProvider>,
    );
    expect(await screen.findByText(/compare .* with Dataverse: Development/i)).toBeInTheDocument();
    expect(screen.queryByText(/is a simulation/)).not.toBeInTheDocument();
  });
});
