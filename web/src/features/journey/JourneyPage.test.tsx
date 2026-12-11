import type { ReactNode } from 'react';
import { fireEvent, render, screen, within } from '@testing-library/react';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { DefinitionProvider, bundledSample, useDefinition } from '@/state/DefinitionContext';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { JourneyPage } from './JourneyPage';
import { TransitionInspector } from './TransitionInspector';
import { StepInspector } from './StepInspector';
import { fieldCatalog } from './conditions';

let latest: ServiceDefinition;
function Probe() {
  latest = useDefinition().definition;
  return null;
}
function wrap(ui: ReactNode, initial: ServiceDefinition = structuredClone(bundledSample)) {
  return render(
    <DefinitionProvider initial={initial}>
      <FluentProvider theme={webLightTheme}>
        {ui}
        <Probe />
      </FluentProvider>
    </DefinitionProvider>,
  );
}

/** Renders an inspector bound to the live definition, like JourneyPage does. */
function TransitionHarness({ id }: { id: string }) {
  const { definition, update, lang } = useDefinition();
  const tr = definition.journey.transitions.find((t) => t.id === id);
  if (!tr) return <div>deleted</div>;
  return (
    <TransitionInspector def={definition} transition={tr} update={update} lang={lang} catalog={fieldCatalog(definition)} issues={[]} onSelectStep={() => {}} onDeleted={() => {}} />
  );
}
function StepHarness({ id }: { id: string }) {
  const { definition, update, lang } = useDefinition();
  const step = definition.journey.steps.find((s) => s.id === id);
  if (!step) return <div>deleted</div>;
  return (
    <StepInspector
      def={definition}
      step={step}
      update={update}
      lang={lang}
      catalog={fieldCatalog(definition)}
      issues={[]}
      onSelectTransition={() => {}}
      onRenamed={() => {}}
      onDeleted={() => {}}
    />
  );
}
const tr = (id: string) => latest.journey.transitions.find((t) => t.id === id)!;
const step = (id: string) => latest.journey.steps.find((s) => s.id === id)!;

describe('JourneyPage', () => {
  it('renders the canvas, live validation counts and the start step inspector', () => {
    wrap(<JourneyPage />);
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Journey');
    expect(screen.getByTestId('journey-canvas')).toBeInTheDocument();
    expect(screen.getByTestId('error-count')).toHaveTextContent('0 errors');
    expect(within(screen.getByTestId('step-inspector')).getAllByText('Submit application').length).toBeGreaterThan(0);
  });

  it('adds a step from the palette and selects it', async () => {
    wrap(<JourneyPage />);
    fireEvent.click(screen.getByRole('button', { name: /add step/i }));
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Parallel split' }));
    expect(latest.journey.steps.at(-1)).toMatchObject({ id: 'split2', type: 'parallelSplit' });
    // new split has no branches yet → validation reports errors
    expect(screen.getByTestId('error-count')).not.toHaveTextContent('0 errors');
    expect(screen.getByTestId('step-inspector')).toBeInTheDocument();
  });
});

describe('TransitionInspector rule builder', () => {
  it('edits nested AND/OR conditions on the decision path', () => {
    wrap(<TransitionHarness id="t6" />);
    const rules = screen.getAllByTestId('condition-rule');
    expect(rules).toHaveLength(3);
    // switch the root group from OR to AND
    fireEvent.change(screen.getAllByLabelText('Group operator')[0], { target: { value: 'and' } });
    expect(tr('t6').condition?.op).toBe('and');
    // add a rule to the root group, pick a choice field and an option
    fireEvent.click(screen.getAllByRole('button', { name: 'Rule' }).at(-1)!); // root group's button comes last
    const added = screen.getAllByTestId('condition-rule').at(-1)!;
    fireEvent.change(within(added).getByLabelText('Field'), { target: { value: 'form.renewalPeriodYears' } });
    const valueSelect = within(screen.getAllByTestId('condition-rule').at(-1)!).getByLabelText('Value') as HTMLSelectElement;
    const firstOption = Array.from(valueSelect.options).find((o) => o.value !== '')!;
    fireEvent.change(valueSelect, { target: { value: firstOption.value } });
    const leaf = tr('t6').condition!.conditions!.at(-1)!;
    expect(leaf).toMatchObject({ op: 'compare', left: 'form.renewalPeriodYears', operator: 'eq' });
    expect(typeof leaf.right).toBe('number'); // choice values keep their type
  });

  it('switches to the default path, which clears the condition', () => {
    wrap(<TransitionHarness id="t6" />);
    fireEvent.click(screen.getByRole('switch', { name: /default \(else\) path/i }));
    expect(tr('t6')).toMatchObject({ isDefault: true });
    expect(tr('t6').condition).toBeUndefined();
    expect(tr('t7').isDefault).toBe(false);
  });

  it('adds an action to a transition', () => {
    wrap(<TransitionHarness id="t13" />);
    fireEvent.click(screen.getByRole('button', { name: 'Add action' }));
    expect(tr('t13').actions).toEqual([{ actionId: bundledSample.actions![0].id }]);
  });
});

describe('StepInspector', () => {
  it('configures a quorum join', () => {
    wrap(<StepHarness id="join" />);
    const waitFor = screen.getByRole('combobox', { name: 'Wait for' });
    fireEvent.change(waitFor, { target: { value: 'quorum' } });
    expect(step('join').join).toMatchObject({ mode: 'quorum', quorum: 2, splitStepId: 'split' });
  });

  it('adds an outcome and a loop guard', () => {
    wrap(<StepHarness id="inspection" />);
    fireEvent.click(screen.getByRole('button', { name: 'Outcome' }));
    expect(step('inspection').outcomes).toHaveLength(3);
    fireEvent.click(screen.getByRole('switch', { name: /limit how many times/i }));
    expect(step('inspection').loop).toEqual({ maxIterations: 3 });
  });

  it('switches an approval policy to a committee with quorum', () => {
    wrap(<StepHarness id="approve" />);
    fireEvent.change(screen.getByRole('combobox', { name: 'Mode' }), { target: { value: 'committee' } });
    const policy = () => latest.approvalPolicies!.find((p) => p.id === 'apRenewal')!;
    expect(policy().mode).toBe('committee');
    fireEvent.change(screen.getByRole('combobox', { name: 'Quorum' }), { target: { value: 'count' } });
    fireEvent.change(screen.getByRole('spinbutton', { name: 'N' }), { target: { value: '2' } });
    expect(policy().committee).toMatchObject({ quorumType: 'count', quorumValue: 2 });
  });

  it('adds a sequential approval level with a threshold', () => {
    wrap(<StepHarness id="approve" />);
    expect(screen.getAllByTestId('approval-level')).toHaveLength(2);
    fireEvent.click(screen.getByRole('button', { name: 'Add level' }));
    const levels = latest.approvalPolicies!.find((p) => p.id === 'apRenewal')!.levels!;
    expect(levels).toHaveLength(3);
    const lastLevel = screen.getAllByTestId('approval-level').at(-1)!;
    fireEvent.click(within(lastLevel).getByRole('switch', { name: /threshold/i }));
    expect(latest.approvalPolicies!.find((p) => p.id === 'apRenewal')!.levels!.at(-1)!.when).toMatchObject({ op: 'compare', operator: 'gt' });
  });

  it('deletes a step together with its transitions', () => {
    wrap(<StepHarness id="info" />);
    fireEvent.click(screen.getByRole('button', { name: 'Delete step' }));
    expect(latest.journey.steps.some((s) => s.id === 'info')).toBe(false);
    expect(latest.journey.transitions.some((t) => t.from === 'info' || t.to === 'info')).toBe(false);
  });
});

describe('Case statuses and sub-processes from the journey', () => {
  const noStatuses = () => {
    const d = structuredClone(bundledSample) as ServiceDefinition;
    delete d.journey.statusModel;
    for (const s of d.journey.steps) delete s.status;
    delete d.sla;
    delete d.data!.statusMappings;
    return d;
  };

  it('opens the status editor from an empty Case status and adds statuses', () => {
    wrap(<JourneyPage />, noStatuses());
    expect(screen.getByRole('combobox', { name: 'Case status' })).toHaveTextContent('No statuses yet');
    fireEvent.click(screen.getByTestId('manage-statuses'));
    const panel = screen.getByTestId('status-panel');
    fireEvent.click(within(panel).getByRole('button', { name: 'Use a starter set' }));
    expect(latest.journey.statusModel!.map((x) => x.id)).toEqual(['submitted', 'underReview', 'infoRequested', 'completed', 'rejected']);
    fireEvent.click(within(panel).getAllByRole('button', { name: 'Add status' })[0]);
    const editor = screen.getByTestId('status-editor');
    fireEvent.change(within(editor).getByRole('textbox', { name: 'Label (AR)' }), { target: { value: 'مؤرشف' } });
    fireEvent.click(within(editor).getByRole('switch', { name: /visible to applicant/i }));
    expect(latest.journey.statusModel!.at(-1)).toMatchObject({ id: 'newStatus', label: { en: 'New status', ar: 'مؤرشف' }, visibleToApplicant: false });
    fireEvent.click(within(panel).getAllByRole('button', { name: 'Move up' }).at(-1)!);
    expect(latest.journey.statusModel!.at(-2)!.id).toBe('newStatus');
  });

  it('warns when the service has no statuses', () => {
    wrap(<JourneyPage />, noStatuses());
    expect(screen.getByText(/Add them under Statuses/)).toBeInTheDocument();
  });

  it('creates a sub-process and edits its flow on the canvas', () => {
    wrap(<JourneyPage />);
    fireEvent.click(screen.getByTestId('open-subprocesses'));
    fireEvent.click(within(screen.getByTestId('subprocess-panel')).getAllByRole('button', { name: 'Add sub-process' })[0]);
    expect(latest.subProcesses!.at(-1)!.id).toBe('newSubProcess');
    fireEvent.click(screen.getByRole('button', { name: 'Edit flow' }));
    expect(screen.getByTestId('scope-bar')).toHaveTextContent('New sub-process');
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Sub-process: New sub-process');
    fireEvent.click(screen.getByRole('button', { name: /add step/i }));
    fireEvent.click(screen.getByRole('menuitem', { name: 'Task' }));
    expect(latest.subProcesses!.at(-1)!.journey.steps.map((s) => s.type)).toContain('task');
    expect(latest.journey.steps).toEqual(bundledSample.journey.steps);
    fireEvent.click(screen.getByRole('button', { name: 'Back to main journey' }));
    expect(screen.queryByTestId('scope-bar')).not.toBeInTheDocument();
  });
});
