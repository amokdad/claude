import { toFlow } from './toFlow';
import { bundledSample } from '@/state/DefinitionContext';

describe('toFlow', () => {
  it('maps every step and transition', () => {
    const { nodes, edges } = toFlow(bundledSample, 'en');
    expect(nodes).toHaveLength(bundledSample.journey.steps.length);
    expect(edges).toHaveLength(bundledSample.journey.transitions.length);
    expect(nodes.find((n) => n.id === 'review')?.data.label).toBe('Review');
  });

  it('uses Arabic labels when lang is ar', () => {
    const { nodes } = toFlow(bundledSample, 'ar');
    expect(nodes.find((n) => n.id === 'review')?.data.label).toBe('المراجعة');
  });
});
