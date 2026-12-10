import type { Edge, Node } from '@xyflow/react';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';

export interface PathHighlight {
  stepIds: string[];
  transitionIds: string[];
  /** Steps reached by a jump without a transition (fallback, timer, loop guard): pairs [from, to]. */
  jumps?: [string, string][];
  selectedStepId?: string;
}

export interface PathNodeData extends Record<string, unknown> {
  label: string;
  onPath: boolean;
  selected: boolean;
  type: string;
}

/** Journey as React Flow nodes/edges with the simulated path highlighted. Positions come from step.position. */
export function toPathFlow(def: ServiceDefinition, lang: Lang, h: PathHighlight): { nodes: Node<PathNodeData>[]; edges: Edge[] } {
  const onPath = new Set(h.stepIds);
  const taken = new Set(h.transitionIds);
  const nodes: Node<PathNodeData>[] = def.journey.steps.map((s, i) => ({
    id: s.id,
    type: 'pathStep',
    position: s.position ?? { x: 40 + i * 180, y: 80 },
    data: { label: t(s.name, lang), onPath: onPath.has(s.id), selected: s.id === h.selectedStepId, type: s.type },
    draggable: false,
  }));
  const edges: Edge[] = def.journey.transitions.map((tr) => ({
    id: tr.id,
    source: tr.from,
    target: tr.to,
    animated: taken.has(tr.id),
    className: taken.has(tr.id) ? 'sim-taken' : 'sim-idle',
    style: taken.has(tr.id) ? { strokeWidth: 3 } : { opacity: 0.35, strokeDasharray: tr.isDefault ? '6 4' : undefined },
  }));
  for (const [from, to] of h.jumps ?? []) {
    edges.push({ id: `jump:${from}>${to}`, source: from, target: to, animated: true, className: 'sim-taken', style: { strokeWidth: 3, strokeDasharray: '4 4' } });
  }
  return { nodes, edges };
}
