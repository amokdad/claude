import { toFlow } from './toFlow';
import { bundledSample } from '@/state/DefinitionContext';
import { updateTransition } from './model';
import { validateJourney } from './validate';

describe('toFlow', () => {
  it('maps every step and transition, plus one band per lane', () => {
    const { nodes, edges } = toFlow(bundledSample, 'en');
    const steps = nodes.filter((n) => n.type === 'step');
    expect(steps).toHaveLength(bundledSample.journey.steps.length);
    expect(nodes.filter((n) => n.type === 'lane').map((n) => n.id)).toEqual(['lane:portal', 'lane:backoffice', 'lane:system']);
    expect(edges).toHaveLength(bundledSample.journey.transitions.length);
    expect(steps.find((n) => n.id === 'review')?.data.label).toBe('Review');
  });

  it('uses Arabic labels when lang is ar', () => {
    const { nodes } = toFlow(bundledSample, 'ar');
    expect(nodes.find((n) => n.id === 'review')?.data.label).toBe('المراجعة');
  });

  it('labels unlabeled decision edges with their condition and marks issues', () => {
    const d = updateTransition(bundledSample, 't6', { label: undefined, condition: { op: 'compare', left: 'var.totalFee', operator: 'gt', right: 3000 } });
    const { edges } = toFlow(d, 'en', validateJourney(d));
    expect(edges.find((e) => e.id === 't6')?.label).toBe('Total fee > 3000');
    const broken = updateTransition(bundledSample, 't6', { condition: { op: 'and', conditions: [] } });
    const flow = toFlow(broken, 'en', validateJourney(broken));
    expect(flow.edges.find((e) => e.id === 't6')?.data?.severity).toBe('error');
  });
});
