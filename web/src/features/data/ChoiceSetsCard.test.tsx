import { fireEvent, screen, within } from '@testing-library/react';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { useDefinition } from '@/state/DefinitionContext';
import { ChoiceSetsCard } from './ChoiceSetsCard';
import { renderWithDefinition } from './renderWithDefinition';

let latest: ServiceDefinition;
function Probe() {
  latest = useDefinition().definition;
  return null;
}

describe('ChoiceSetsCard', () => {
  it('adds a choice list and an option', () => {
    renderWithDefinition(
      <>
        <ChoiceSetsCard />
        <Probe />
      </>,
    );
    const before = latest.data!.choices!.length;
    fireEvent.click(screen.getByRole('button', { name: 'Add choice list' }));
    expect(latest.data!.choices).toHaveLength(before + 1);
    const set = screen.getAllByTestId('choice-set').at(-1)!;
    fireEvent.click(within(set).getByRole('button', { name: 'Add option' }));
    fireEvent.change(within(set).getByRole('textbox', { name: 'Option 3 (EN)' }), { target: { value: 'Abu Dhabi' } });
    expect(latest.data!.choices!.at(-1)!.options.at(-1)).toEqual({ value: 100000002, label: { en: 'Abu Dhabi' } });
  });
});
