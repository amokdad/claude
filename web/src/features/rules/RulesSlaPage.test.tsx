import { useEffect } from 'react';
import { fireEvent, render, screen, within } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { DefinitionProvider, bundledSample, useDefinition } from '@/state/DefinitionContext';
import type { Lang } from '@/shared/i18n';
import { RulesSlaPage } from './RulesSlaPage';

let current: ServiceDefinition;

function Probe({ lang }: { lang: Lang }) {
  const { definition, setLang } = useDefinition();
  current = definition;
  useEffect(() => setLang(lang), [lang, setLang]);
  return null;
}

function renderPage(path = '/rules', lang: Lang = 'en') {
  const router = createMemoryRouter(
    [
      {
        path: '/rules/*',
        element: (
          <>
            <Probe lang={lang} />
            <RulesSlaPage />
          </>
        ),
      },
    ],
    { initialEntries: [path] },
  );
  return render(
    <DefinitionProvider initial={structuredClone(bundledSample)}>
      <FluentProvider theme={webLightTheme} dir={lang === 'ar' ? 'rtl' : 'ltr'}>
        <RouterProvider router={router} />
      </FluentProvider>
    </DefinitionProvider>,
  );
}

const step = (id: string) => current.journey.steps.find((s) => s.id === id)!;

describe('Rules & SLA page', () => {
  it('lists rule steps with their SLA and reports a consistent sample', () => {
    renderPage();
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Rules & SLA');
    expect(screen.getByText('All rules are consistent')).toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Steps' });
    expect(within(nav).getByRole('button', { name: /^Review/ })).toHaveTextContent('3d');
  });

  it('edits the SLA target of the selected step', () => {
    renderPage('/rules?step=review');
    const target = screen.getByRole('group', { name: 'Target' });
    fireEvent.change(within(target).getByRole('spinbutton', { name: /Days/ }), { target: { value: '5' } });
    expect(current.sla?.policies?.find((p) => p.id === 'slaReview')?.target).toBe('P5D');
  });

  it('shows the escalation chain and adds a timer', () => {
    renderPage('/rules?step=review');
    const chain = screen.getByRole('table', { name: 'Escalation chain and timeout actions' });
    expect(within(chain).getAllByRole('row')).toHaveLength(4); // header + warning + breach + timer
    fireEvent.click(screen.getByRole('button', { name: '+ After a duration' }));
    expect(step('review').timers).toHaveLength(2);
  });

  it('adds an SLA to a step without one', () => {
    renderPage('/rules?step=pay');
    fireEvent.click(screen.getByRole('button', { name: 'Add SLA to this step' }));
    expect(step('pay').slaPolicyId).toBe('slaPay');
  });

  it('sets visibility per role', () => {
    renderPage('/rules?step=review');
    fireEvent.click(screen.getByRole('tab', { name: 'Visibility' }));
    const role = current.org!.roles![0]!;
    const group = screen.getByRole('radiogroup', { name: new RegExp(`${role.name.en} access`) });
    fireEvent.click(within(group).getByRole('radio', { name: 'Edit' }));
    expect(step('review').permissions?.editRoleIds).toEqual([role.id]);
  });

  it('changes the assignment strategy type', () => {
    renderPage('/rules?step=inspection');
    fireEvent.click(screen.getByRole('tab', { name: 'Assignment' }));
    fireEvent.change(screen.getByRole('combobox', { name: 'Type' }), { target: { value: 'roundRobin' } });
    expect(current.assignmentStrategies?.find((s) => s.id === 'asgInspectorsLeastLoaded')?.type).toBe('roundRobin');
  });

  it('adds a notification with a new en/ar template', () => {
    renderPage('/rules?step=review');
    fireEvent.click(screen.getByRole('tab', { name: 'Notifications' }));
    fireEvent.click(screen.getByRole('button', { name: '+ Add notification' }));
    const added = step('review').onEnter?.at(-1);
    expect(added).toBeDefined();
    const action = current.actions?.find((a) => a.id === added!.actionId);
    expect(action?.type).toBe('notify');
    fireEvent.change(screen.getByRole('textbox', { name: 'Subject (AR)' }), { target: { value: 'تم استلام طلبك' } });
    expect(current.actions?.find((a) => a.id === added!.actionId)?.notify?.subject?.ar).toBe('تم استلام طلبك');
  });

  it('configures the payment step', () => {
    renderPage('/rules?step=pay');
    fireEvent.click(screen.getByRole('tab', { name: 'Payment' }));
    fireEvent.click(screen.getByRole('checkbox', { name: 'Wallet' }));
    expect(step('pay').payment?.methods).toEqual(['card', 'bankTransfer', 'wallet']);
  });

  it('calculates fees from sample values', () => {
    renderPage('/rules?view=fees');
    fireEvent.change(screen.getByRole('textbox', { name: 'form.renewalPeriodYears' }), { target: { value: '2' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'form.activity.riskLevel' }), { target: { value: 'high' } });
    expect(screen.getByTestId('fee-total')).toHaveTextContent('3,760');
  });

  it('adds a holiday to a calendar', () => {
    renderPage('/rules?view=calendars');
    fireEvent.click(screen.getByRole('button', { name: '+ Add holiday' }));
    expect(current.sla?.calendars?.[0]?.holidays).toHaveLength(3);
  });

  it('sets an out-of-office delegate', () => {
    renderPage('/rules?view=delegation');
    fireEvent.click(screen.getByRole('switch', { name: 'Out of office Omar Saleh' }));
    fireEvent.change(screen.getByRole('combobox', { name: 'Delegate to Omar Saleh' }), { target: { value: 'uYousef' } });
    expect(current.org?.users?.find((u) => u.id === 'uOmar')?.outOfOffice?.delegateUserId).toBe('uYousef');
  });

  it('renders in Arabic', () => {
    renderPage('/rules?step=review', 'ar');
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('القواعد ومستوى الخدمة');
    expect(screen.getByRole('tab', { name: 'الصلاحيات' })).toBeInTheDocument();
  });
});

describe('Variables tab', () => {
  it('lists, adds and renames variables', () => {
    renderPage('/rules?view=variables');
    expect(screen.getByRole('region', { name: 'Total fee' })).toBeInTheDocument();
    fireEvent.click(screen.getAllByRole('button', { name: 'Add variable' })[0]);
    expect(current.variables!.at(-1)!.id).toBe('newVariable');
    const card = screen.getByRole('region', { name: 'New variable' });
    const id = within(card).getByRole('textbox', { name: 'Id' });
    fireEvent.change(id, { target: { value: 'riskScore' } });
    fireEvent.blur(id);
    expect(current.variables!.at(-1)!.id).toBe('riskScore');
  });
});
