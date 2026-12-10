import { MarkerType, type Edge, type Node } from '@xyflow/react';
import type { Channel, ServiceDefinition, Step, Transition } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import { LANE_HEIGHT, laneIndex, lanesOf } from './model';
import { describeCondition, fieldCatalog } from './conditions';
import type { JourneyIssue, Severity } from './validate';

export interface StepNodeData extends Record<string, unknown> {
  step: Step;
  label: string;
  isStart: boolean;
  severity?: Severity;
  lang: Lang;
}

export interface LaneNodeData extends Record<string, unknown> {
  channel: Channel;
  label: string;
  width: number;
}

export interface TransitionEdgeData extends Record<string, unknown> {
  transition: Transition;
  severity?: Severity;
}

export type JourneyNode = Node<StepNodeData, 'step'> | Node<LaneNodeData, 'lane'>;

const worst = (issues: JourneyIssue[]): Severity | undefined =>
  issues.some((i) => i.severity === 'error') ? 'error' : issues.length ? 'warning' : undefined;

/** Text shown on an edge: explicit label, else the outcome, else the condition summary. */
export function edgeLabel(tr: Transition, def: ServiceDefinition, lang: Lang, catalog = fieldCatalog(def)): string {
  const explicit = t(tr.label, lang);
  if (explicit) return explicit;
  if (tr.outcomeId) {
    const o = def.journey.steps.find((s) => s.id === tr.from)?.outcomes?.find((x) => x.id === tr.outcomeId);
    if (o) return t(o.label, lang);
  }
  if (tr.isDefault) return lang === 'ar' ? 'خلاف ذلك' : 'else';
  const c = describeCondition(tr.condition, def, lang, catalog);
  return c.length > 40 ? `${c.slice(0, 38)}…` : c;
}

/** Pure mapping from the definition's journey to React Flow nodes/edges, including lane bands. */
export function toFlow(
  def: ServiceDefinition,
  lang: Lang,
  issues: JourneyIssue[] = [],
): { nodes: JourneyNode[]; edges: Edge<TransitionEdgeData>[] } {
  const { journey } = def;
  const lanes = lanesOf(journey);
  const maxX = Math.max(1200, ...journey.steps.map((s) => (s.position?.x ?? 0) + 320));
  const catalog = fieldCatalog(def);

  const laneNodes: Node<LaneNodeData, 'lane'>[] = lanes.map((l, i) => ({
    id: `lane:${l.channel}`,
    type: 'lane',
    position: { x: -40, y: i * LANE_HEIGHT },
    data: { channel: l.channel, label: t(l.label, lang), width: maxX + 80 },
    draggable: false,
    selectable: false,
    connectable: false,
    deletable: false,
    focusable: false,
    zIndex: -1,
    style: { width: maxX + 80, height: LANE_HEIGHT },
  }));

  const stepNodes: Node<StepNodeData, 'step'>[] = journey.steps.map((step, i) => ({
    id: step.id,
    type: 'step',
    position: step.position ?? { x: 40 + i * 200, y: laneIndex(journey, step.channel) * LANE_HEIGHT + 68 },
    data: {
      step,
      label: t(step.name, lang),
      isStart: journey.startStepId === step.id,
      severity: worst(issues.filter((x) => x.stepId === step.id)),
      lang,
    },
  }));

  const edges: Edge<TransitionEdgeData>[] = journey.transitions.map((tr) => {
    const severity = worst(issues.filter((x) => x.transitionId === tr.id));
    const color = severity === 'error' ? '#c50f1f' : tr.isLoopBack ? '#8a8886' : undefined;
    return {
      id: tr.id,
      source: tr.from,
      target: tr.to,
      label: edgeLabel(tr, def, lang, catalog) || undefined,
      animated: !!tr.isLoopBack,
      markerEnd: { type: MarkerType.ArrowClosed, ...(color ? { color } : {}) },
      style: {
        ...(tr.isDefault ? { strokeDasharray: '6 4' } : {}),
        ...(color ? { stroke: color } : {}),
      },
      data: { transition: tr, severity },
    };
  });

  return { nodes: [...laneNodes, ...stepNodes], edges };
}
