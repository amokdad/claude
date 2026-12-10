import type { Edge, Node } from '@xyflow/react';
import type { ServiceDefinition, Step } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';

export interface StepNodeData extends Record<string, unknown> {
  step: Step;
  label: string;
}

/** Pure mapping from the definition's journey to React Flow nodes/edges. Positions come from step.position. */
export function toFlow(def: ServiceDefinition, lang: Lang): { nodes: Node<StepNodeData>[]; edges: Edge[] } {
  const nodes: Node<StepNodeData>[] = def.journey.steps.map((step, i) => ({
    id: step.id,
    type: 'step',
    position: step.position ?? { x: 40 + i * 200, y: 80 },
    data: { step, label: t(step.name, lang) },
  }));

  const edges: Edge[] = def.journey.transitions.map((tr) => ({
    id: tr.id,
    source: tr.from,
    target: tr.to,
    label: t(tr.label, lang) || undefined,
    animated: false,
    style: tr.isDefault ? { strokeDasharray: '6 4' } : undefined,
    data: { transition: tr },
  }));

  return { nodes, edges };
}
