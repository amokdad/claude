import { fireEvent, screen, within } from '@testing-library/react';
import { OrgPage } from './OrgPage';
import { dataverseStore } from '../data/useDataverse';
import { fakeFetch } from '../data/testFixtures';
import { renderWithDefinition } from '../data/renderWithDefinition';

describe('OrgPage', () => {
  beforeEach(() => {
    dataverseStore.reset();
    vi.stubGlobal('fetch', vi.fn(fakeFetch()));
  });
  afterEach(() => vi.unstubAllGlobals());

  it('lists teams and offers to bind an owned team that already exists', async () => {
    renderWithDefinition(<OrgPage />);
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Organization');
    const teams = screen.getByRole('table', { name: 'Teams' });
    expect(within(teams).getByText('Reviewers – North')).toBeInTheDocument();
    const bind = await screen.findByRole('button', { name: 'Bind to existing' });
    fireEvent.click(bind);
    expect(screen.queryByRole('button', { name: 'Bind to existing' })).not.toBeInTheDocument();
  });

  it('adds an owned team', () => {
    renderWithDefinition(<OrgPage />);
    fireEvent.change(screen.getByPlaceholderText('Name'), { target: { value: 'Field agents' } });
    fireEvent.click(screen.getByRole('button', { name: 'Add team' }));
    expect(within(screen.getByRole('table', { name: 'Teams' })).getByText('Field agents')).toBeInTheDocument();
  });

  it('shows workload and toggles out of office', async () => {
    renderWithDefinition(<OrgPage />);
    fireEvent.click(screen.getByRole('tab', { name: 'Users' }));
    expect(await screen.findByLabelText('6 open cases')).toBeInTheDocument();
    const omar = screen.getByRole('switch', { name: 'Omar Saleh out of office' });
    expect(omar).not.toBeChecked();
    fireEvent.click(omar);
    expect(screen.getByRole('switch', { name: 'Omar Saleh out of office' })).toBeChecked();
    expect(screen.getByRole('combobox', { name: 'Omar Saleh delegate' })).toBeInTheDocument();
  });

  it('edits table permissions for the portal role', () => {
    renderWithDefinition(<OrgPage />);
    fireEvent.click(screen.getByRole('tab', { name: 'Roles' }));
    const editor = screen.getByRole('group', { name: /Applicant table permissions/ });
    const before = within(editor).getAllByRole('button', { name: 'Remove permission' }).length;
    fireEvent.click(within(editor).getByRole('button', { name: 'Add permission' }));
    expect(within(editor).getAllByRole('button', { name: 'Remove permission' })).toHaveLength(before + 1);
  });

  it('shows the business unit tree', () => {
    renderWithDefinition(<OrgPage />);
    fireEvent.click(screen.getByRole('tab', { name: 'Business units' }));
    const tree = screen.getByRole('list', { name: 'Business units' });
    expect(within(tree).getByText('North region')).toBeInTheDocument();
  });
});
