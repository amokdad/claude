import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { DataPage } from './DataPage';
import { dataverseStore } from './useDataverse';
import { fakeFetch } from './testFixtures';
import { renderWithDefinition } from './renderWithDefinition';

describe('DataPage', () => {
  beforeEach(() => {
    dataverseStore.reset();
    vi.stubGlobal('fetch', vi.fn(fakeFetch()));
  });
  afterEach(() => vi.unstubAllGlobals());

  it('shows the catalog from the connected environment', async () => {
    renderWithDefinition(<DataPage />);
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Data catalog');
    await screen.findByText(/3 tables read/);
    const tables = screen.getByRole('list', { name: 'Tables' });
    expect(within(tables).getByText('vsd_payment')).toBeInTheDocument();
    expect(within(tables).getByText('vsd_licenserenewal')).toBeInTheDocument();
  });

  it('binds an existing table and reports drift', async () => {
    renderWithDefinition(<DataPage />);
    await screen.findByText(/3 tables read/);
    fireEvent.click(within(screen.getByRole('list', { name: 'Tables' })).getByText('vsd_payment'));
    fireEvent.click(screen.getByRole('button', { name: 'Use this table' }));
    expect(await screen.findByRole('button', { name: 'Remove from design' })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Check drift' }));
    expect(await screen.findByText('1 to review')).toBeInTheDocument();
  });

  it('falls back to the design when the API is unreachable', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => Promise.reject(new Error('offline'))));
    renderWithDefinition(<DataPage />);
    expect(await screen.findByText(/API is not reachable/)).toBeInTheDocument();
    await waitFor(() => expect(within(screen.getByRole('list', { name: 'Tables' })).getAllByRole('button').length).toBe(6));
  });
});
