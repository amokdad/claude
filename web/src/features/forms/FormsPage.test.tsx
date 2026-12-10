import { fireEvent, render, screen, within } from '@testing-library/react';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { DefinitionProvider, bundledSample, useDefinition } from '@/state/DefinitionContext';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { FormsPage } from './FormsPage';

let latest: ServiceDefinition;
function Spy() {
  latest = useDefinition().definition;
  return null;
}

function renderPage() {
  return render(
    <DefinitionProvider initial={bundledSample}>
      <FluentProvider theme={webLightTheme}>
        <FormsPage />
        <Spy />
      </FluentProvider>
    </DefinitionProvider>,
  );
}

const stepButton = (name: RegExp) => within(screen.getByRole('toolbar', { name: 'Journey steps' })).getByRole('button', { name });
const preview = () => screen.getByTestId('preview-stage');
const appForm = () => latest.forms!.find((f) => f.id === 'renewalApplication')!;

describe('FormsPage', () => {
  it('shows the submit step form with canvas, properties and Power Pages preview', () => {
    renderPage();
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Forms');
    expect(screen.getByRole('region', { name: 'Section License' })).toBeInTheDocument();
    expect(screen.getByTestId('field-license')).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByLabelText('Field properties')).toBeInTheDocument();
    expect(screen.getByTestId('power-pages-preview')).toHaveTextContent('Trade License Renewal');
    // Bound vs owned badges on the canvas.
    expect(within(screen.getByTestId('field-license')).getByText('Bound')).toBeInTheDocument();
    expect(within(screen.getByTestId('field-employees')).getByText('Owned')).toBeInTheDocument();
  });

  it('adds a field from the palette to the selected section', () => {
    renderPage();
    fireEvent.click(screen.getByTestId('field-mobile'));
    fireEvent.click(screen.getByRole('button', { name: 'Add Email' }));
    const renewal = appForm().sections.find((s) => s.id === 'renewal')!;
    expect(renewal.fields.at(-1)).toMatchObject({ id: 'newEmail', type: 'email', binding: { mode: 'owned', column: 'vsd_newemail' } });
    expect(screen.getByTestId('field-newEmail')).toHaveAttribute('aria-selected', 'true');
  });

  it('edits labels in English and Arabic and shows them in the preview', () => {
    renderPage();
    fireEvent.click(screen.getByTestId('field-companyName'));
    fireEvent.change(screen.getByLabelText(/^Label \(English\)/), { target: { value: 'Trade name' } });
    fireEvent.change(screen.getByLabelText(/^Label \(Arabic\)/), { target: { value: 'الاسم التجاري' } });
    expect(appForm().sections[0].fields[1].label).toEqual({ en: 'Trade name', ar: 'الاسم التجاري' });
    expect(within(preview()).getByText('Trade name')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Preview in Arabic' }));
    expect(preview()).toHaveAttribute('dir', 'rtl');
    expect(within(preview()).getByText('الاسم التجاري')).toBeInTheDocument();
    expect(within(preview()).getByRole('button', { name: 'التالي' })).toBeInTheDocument();
  });

  it('switches a field to bound and marks it required', () => {
    renderPage();
    fireEvent.click(screen.getByTestId('field-employees'));
    fireEvent.click(screen.getByRole('radio', { name: 'Bound' }));
    fireEvent.click(screen.getByRole('checkbox', { name: 'Required' }));
    const employees = appForm().sections[1].fields.find((f) => f.id === 'employees')!;
    expect(employees.binding?.mode).toBe('bound');
    expect(employees.required).toBe(true);
  });

  it('runs the multistep form with validation and conditional fields', () => {
    renderPage();
    const pv = () => within(preview());
    fireEvent.click(pv().getByRole('button', { name: 'Next' }));
    expect(pv().getByText(/could not be submitted/)).toBeInTheDocument();

    fireEvent.change(pv().getByLabelText(/^Trade license/), { target: { value: 'vsd_tradelicense #1' } });
    fireEvent.change(pv().getByLabelText(/^Business activity/), { target: { value: 'vsd_activity #2' } });
    fireEvent.click(pv().getByRole('button', { name: 'Next' }));
    expect(pv().getByText('Renewal details', { selector: 'h3' })).toBeInTheDocument();

    expect(pv().queryByLabelText(/New premises address/)).not.toBeInTheDocument();
    fireEvent.click(pv().getByRole('radio', { name: 'Yes' }));
    expect(pv().getByLabelText(/New premises address/)).toBeInTheDocument();

    fireEvent.change(pv().getByLabelText(/Contact email/), { target: { value: 'bad' } });
    expect(pv().getByText('Enter a valid email address')).toBeInTheDocument();
  });

  it('shows the model-driven preview for back-office steps', () => {
    renderPage();
    fireEvent.click(stepButton(/^Review/));
    const md = screen.getByTestId('model-driven-preview');
    expect(within(md).getByRole('toolbar', { name: 'Command bar' })).toHaveTextContent('Recommend');
    expect(within(md).getByLabelText('Business process flow')).toHaveTextContent('Review');
    expect(screen.getByRole('tab', { name: 'Model-driven form preview' })).toBeInTheDocument();
  });

  it('creates a form for a step that has none', () => {
    renderPage();
    fireEvent.click(stepButton(/^Pay/));
    fireEvent.click(screen.getByRole('button', { name: 'Create form' }));
    expect(latest.journey.steps.find((s) => s.id === 'pay')?.formId).toBe('payForm');
    expect(screen.getByTestId('power-pages-preview')).toBeInTheDocument();
  });

  it('saves a draft and resumes it from the applicant dashboard; resubmission opens the info step', () => {
    renderPage();
    const pv = () => within(preview());
    fireEvent.click(pv().getByRole('button', { name: 'Save draft' }));
    fireEvent.click(screen.getByRole('tab', { name: 'Applicant dashboard' }));
    const dash = screen.getByTestId('applicant-dashboard');
    expect(within(dash).getByText('Information requested')).toBeInTheDocument();
    fireEvent.click(within(dash).getByRole('button', { name: 'Resume' }));
    expect(screen.getByTestId('power-pages-preview')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('tab', { name: 'Applicant dashboard' }));
    fireEvent.click(within(screen.getByTestId('applicant-dashboard')).getByRole('button', { name: 'Update and resubmit' }));
    expect(stepButton(/^Request info/)).toHaveAttribute('aria-pressed', 'true');
  });
});
