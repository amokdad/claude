import { bundledSample } from '@/state/DefinitionContext';
import { toPathFlow } from './pathFlow';

describe('toPathFlow', () => {
  it('highlights steps and transitions on the path and draws jumps', () => {
    const { nodes, edges } = toPathFlow(bundledSample, 'en', {
      stepIds: ['submit', 'review'],
      transitionIds: ['t1'],
      jumps: [['noc', 'inspection']],
      selectedStepId: 'review',
    });
    expect(nodes).toHaveLength(bundledSample.journey.steps.length);
    expect(nodes.find((n) => n.id === 'review')!.data).toMatchObject({ onPath: true, selected: true });
    expect(nodes.find((n) => n.id === 'pay')!.data.onPath).toBe(false);
    expect(edges.find((e) => e.id === 't1')!.animated).toBe(true);
    expect(edges.find((e) => e.id === 't2')!.animated).toBe(false);
    expect(edges.find((e) => e.id === 'jump:noc>inspection')).toBeDefined();
  });
});
