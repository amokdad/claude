import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  Background,
  BackgroundVariant,
  Controls,
  MiniMap,
  ReactFlow,
  type Connection,
  type Edge,
  type NodeTypes,
  useEdgesState,
  useNodesState,
} from '@xyflow/react';
import '@xyflow/react/dist/style.css';
import { Badge, Button, makeStyles, Menu, MenuItem, MenuList, MenuPopover, MenuTrigger, MessageBar, MessageBarActions, MessageBarBody, Text, tokens } from '@fluentui/react-components';
import { AddRegular, ArrowLeftRegular, CursorClickRegular, FlowchartRegular, TagMultipleRegular } from '@fluentui/react-icons';
import { EmptyState } from '@/shared/States';
import type { ServiceDefinition, StepType } from '@/generated/serviceDefinition';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { t } from '@/shared/i18n';
import { toFlow, type JourneyNode, type TransitionEdgeData } from './toFlow';
import { StepNode } from './StepNode';
import { LaneNode } from './LaneNode';
import { StepInspector } from './StepInspector';
import { TransitionInspector } from './TransitionInspector';
import { IssueList } from './IssueList';
import { StatusPanel } from './StatusPanel';
import { SubProcessPanel } from './SubProcessPanel';
import { scopeTo, unscope } from './subprocesses';
import { fieldCatalog } from './conditions';
import { L } from './labels';
import { addStep, connect, createStep, deleteSteps, deleteTransitions, LANE_HEIGHT, laneIndex, lanesOf, moveStep, reconnect, STEP_TYPES } from './model';
import { issuesFor, validateJourney, type JourneyIssue } from './validate';

const nodeTypes: NodeTypes = { step: StepNode, lane: LaneNode };

const useStyles = makeStyles({
  layout: {
    display: 'grid',
    gridTemplateColumns: 'minmax(0, 1fr) 380px',
    gap: tokens.spacingHorizontalL,
    '@media (max-width: 1100px)': { gridTemplateColumns: 'minmax(0, 1fr)' },
  },
  main: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS, minWidth: 0 },
  canvas: {
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusXLarge,
    background: tokens.colorNeutralBackground1,
    boxShadow: tokens.shadow2,
    overflow: 'hidden',
    height: 'clamp(520px, calc(100vh - 290px), 760px)',
  },
  inspector: {
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusXLarge,
    background: tokens.colorNeutralBackground1,
    boxShadow: tokens.shadow2,
    padding: tokens.spacingHorizontalL,
    maxHeight: 'clamp(520px, calc(100vh - 290px), 760px)',
    overflowY: 'auto',
    overflowX: 'hidden',
    '& .fui-Input, & .fui-Select': { minWidth: '0', width: '100%' },
    '& .fui-Field': { minWidth: '0' },
  },
  issues: { maxHeight: '200px', overflowY: 'auto', borderRadius: tokens.borderRadiusLarge },
  legend: { display: 'flex', gap: tokens.spacingHorizontalM, color: tokens.colorNeutralForeground3, flexWrap: 'wrap' },
});

type Selection = { kind: 'step' | 'transition'; id: string } | { kind: 'statuses'; focus?: string } | { kind: 'subprocesses' } | undefined;

/** Deep links: /journey?panel=statuses|subprocesses and /journey?scope=<subProcessId>. */
function initialQuery(): { panel?: string; scope?: string } {
  if (typeof window === 'undefined') return {};
  const q = new URLSearchParams(window.location.search);
  return { panel: q.get('panel') ?? undefined, scope: q.get('scope') ?? undefined };
}

const PALETTE: { type: StepType; en: string; ar: string }[] = [
  { type: 'task', en: 'Task', ar: 'مهمة' },
  { type: 'approval', en: 'Approval', ar: 'اعتماد' },
  { type: 'decision', en: 'Decision (exclusive)', ar: 'قرار' },
  { type: 'parallelSplit', en: 'Parallel split', ar: 'تفرع متوازي' },
  { type: 'parallelJoin', en: 'Parallel join', ar: 'دمج متوازي' },
  { type: 'subProcess', en: 'Sub-process', ar: 'عملية فرعية' },
  { type: 'payment', en: 'Payment', ar: 'الدفع' },
  { type: 'automated', en: 'Automated', ar: 'آلي' },
  { type: 'timer', en: 'Timer / wait', ar: 'مؤقت' },
  { type: 'notification', en: 'Notification', ar: 'إشعار' },
  { type: 'end', en: 'End', ar: 'النهاية' },
  { type: 'start', en: 'Start', ar: 'البداية' },
];

/**
 * Journey designer: swimlane canvas (portal / back office / automated) over the shared
 * definition. Drag steps between lanes to change channel, drag handles to connect, select a
 * step or transition to edit it in the inspector. Validation runs live on every change.
 */
export function JourneyPage() {
  const s = useStyles();
  const { definition: root, update: rootUpdate, lang } = useDefinition();
  const [query] = useState(initialQuery);
  // Which journey the canvas edits: the main one, or an embedded sub-process.
  const [scopeId, setScopeId] = useState<string | undefined>(query.scope);
  const scope = scopeId && root.subProcesses?.some((x) => x.id === scopeId) ? scopeId : undefined;
  const scopeName = scope ? t(root.subProcesses!.find((x) => x.id === scope)!.name, lang) || scope : undefined;
  const def = useMemo(() => scopeTo(root, scope), [root, scope]);
  const update = useCallback(
    (fn: (d: ServiceDefinition) => ServiceDefinition) => rootUpdate((d) => unscope(d, fn(scopeTo(d, scope)), scope)),
    [rootUpdate, scope],
  );
  const issues = useMemo(() => validateJourney(def), [def]);
  const catalog = useMemo(() => fieldCatalog(def), [def]);
  const flow = useMemo(() => toFlow(def, lang, issues), [def, lang, issues]);
  const [selection, setSelection] = useState<Selection>(() =>
    query.panel === 'statuses'
      ? { kind: 'statuses' }
      : query.panel === 'subprocesses'
        ? { kind: 'subprocesses' }
        : def.journey.startStepId
          ? { kind: 'step', id: def.journey.startStepId }
          : undefined,
  );
  const openScope = (id: string | undefined, stepId?: string) => {
    setScopeId(id);
    const j = scopeTo(root, id).journey;
    const target = stepId ?? j.startStepId;
    setSelection(target ? { kind: 'step', id: target } : undefined);
  };

  // React Flow needs local node/edge state for smooth dragging; the definition stays the source of truth.
  const [nodes, setNodes, onNodesChange] = useNodesState<JourneyNode>(flow.nodes);
  const [edges, setEdges, onEdgesChange] = useEdgesState<Edge<TransitionEdgeData>>(flow.edges);
  useEffect(() => {
    setNodes(flow.nodes.map((n) => (n.type === 'step' ? { ...n, selected: selection?.kind === 'step' && selection.id === n.id } : n)));
    setEdges(flow.edges.map((e) => ({ ...e, selected: selection?.kind === 'transition' && selection.id === e.id })));
  }, [flow, selection, setNodes, setEdges]);

  const onDragStop = useCallback(
    (_: unknown, __: JourneyNode, dragged: JourneyNode[]) =>
      update((d) => dragged.filter((n) => n.type === 'step').reduce((acc, n) => moveStep(acc, n.id, n.position), d)),
    [update],
  );
  const onConnect = useCallback(
    (c: Connection) => {
      const r = connect(def, c.source, c.target);
      update((d) => (d === def ? r.definition : connect(d, c.source, c.target).definition));
      if (r.transition) setSelection({ kind: 'transition', id: r.transition.id });
    },
    [def, update],
  );
  const onReconnect = useCallback((old: Edge, c: Connection) => update((d) => reconnect(d, old.id, c.source, c.target)), [update]);

  const add = (type: StepType) => {
    const sel = selection?.kind === 'step' ? def.journey.steps.find((x) => x.id === selection.id) : undefined;
    let step = createStep(def, type);
    if (sel?.position) {
      const channel = step.channel ?? sel.channel;
      step = { ...step, position: { x: sel.position.x + 220, y: laneIndex(def.journey, channel) * LANE_HEIGHT + 68 } };
    } else {
      const maxX = Math.max(0, ...def.journey.steps.filter((x) => x.channel === step.channel).map((x) => x.position?.x ?? 0));
      step = { ...step, position: { x: maxX + 220, y: step.position!.y } };
    }
    update((d) => addStep(d, step));
    setSelection({ kind: 'step', id: step.id });
  };

  const pick = (i: JourneyIssue) =>
    i.transitionId ? setSelection({ kind: 'transition', id: i.transitionId }) : i.stepId ? setSelection({ kind: 'step', id: i.stepId }) : undefined;

  const statusCount = root.journey.statusModel?.length ?? 0;
  const selectedStep = selection?.kind === 'step' ? def.journey.steps.find((x) => x.id === selection.id) : undefined;
  const selectedTransition = selection?.kind === 'transition' ? def.journey.transitions.find((x) => x.id === selection.id) : undefined;
  const errors = issues.filter((i) => i.severity === 'error').length;
  const warnings = issues.length - errors;

  return (
    <>
      <PageHeader
        title={scopeName ? `${L('Sub-process', 'عملية فرعية', lang)}: ${scopeName}` : L('Journey', 'الرحلة', lang)}
        subtitle={`${def.journey.steps.length} ${L('steps', 'خطوات', lang)} · ${def.journey.transitions.length} ${L('transitions', 'انتقالات', lang)}`}
        actions={
          <>
            <Badge color={errors ? 'danger' : 'success'} appearance="tint" data-testid="error-count">
              {errors} {L('errors', 'أخطاء', lang)}
            </Badge>
            <Badge color={warnings ? 'warning' : 'informative'} appearance="tint">
              {warnings} {L('warnings', 'تحذيرات', lang)}
            </Badge>
            <Button
              icon={<TagMultipleRegular />}
              data-testid="open-statuses"
              appearance={selection?.kind === 'statuses' ? 'primary' : 'secondary'}
              onClick={() => setSelection(selection?.kind === 'statuses' ? undefined : { kind: 'statuses' })}
            >
              {L('Statuses', 'الحالات', lang)}
              <Badge size="small" appearance="tint" color={statusCount ? 'brand' : 'warning'} style={{ marginInlineStart: tokens.spacingHorizontalXS }}>
                {statusCount}
              </Badge>
            </Button>
            <Button
              icon={<FlowchartRegular />}
              data-testid="open-subprocesses"
              appearance={selection?.kind === 'subprocesses' ? 'primary' : 'secondary'}
              onClick={() => setSelection(selection?.kind === 'subprocesses' ? undefined : { kind: 'subprocesses' })}
            >
              {L('Sub-processes', 'العمليات الفرعية', lang)}
            </Button>
            <Menu>
              <MenuTrigger disableButtonEnhancement>
                <Button appearance="primary" icon={<AddRegular />}>
                  {L('Add step', 'إضافة خطوة', lang)}
                </Button>
              </MenuTrigger>
              <MenuPopover>
                <MenuList>
                  {PALETTE.filter((p) => STEP_TYPES.includes(p.type)).map((p) => (
                    <MenuItem key={p.type} onClick={() => add(p.type)}>
                      {L(p.en, p.ar, lang)}
                    </MenuItem>
                  ))}
                </MenuList>
              </MenuPopover>
            </Menu>
          </>
        }
      />
      <div className={s.layout}>
        <div className={s.main}>
          {scope && (
            <MessageBar intent="info" data-testid="scope-bar">
              <MessageBarBody>
                {L('You are editing the flow of the sub-process', 'أنت تعدّل مسار العملية الفرعية', lang)} <strong>{scopeName}</strong>.{' '}
                {L('Sub-process steps in the main journey run it.', 'تشغّلها خطوات العملية الفرعية في الرحلة الرئيسية.', lang)}
              </MessageBarBody>
              <MessageBarActions>
                <Button size="small" icon={<ArrowLeftRegular />} onClick={() => openScope(undefined)}>
                  {L('Back to main journey', 'العودة إلى الرحلة الرئيسية', lang)}
                </Button>
              </MessageBarActions>
            </MessageBar>
          )}
          <div className={s.canvas} data-testid="journey-canvas">
            <ReactFlow
              nodes={nodes}
              edges={edges}
              nodeTypes={nodeTypes}
              onNodesChange={onNodesChange}
              onEdgesChange={onEdgesChange}
              onNodeDragStop={onDragStop}
              onConnect={onConnect}
              onReconnect={onReconnect}
              edgesReconnectable
              onNodesDelete={(ns) => {
                const ids = ns.filter((n) => n.type === 'step').map((n) => n.id);
                if (ids.length) update((d) => deleteSteps(d, ids));
                setSelection(undefined);
              }}
              onEdgesDelete={(es) => {
                update((d) => deleteTransitions(d, es.map((e) => e.id)));
                setSelection(undefined);
              }}
              onNodeClick={(_, n) => n.type === 'step' && setSelection({ kind: 'step', id: n.id })}
              onEdgeClick={(_, e) => setSelection({ kind: 'transition', id: e.id })}
              onPaneClick={() => setSelection(undefined)}
              deleteKeyCode={['Backspace', 'Delete']}
              fitView
              fitViewOptions={{ padding: 0.06 }}
              minZoom={0.2}
            >
              <Background variant={BackgroundVariant.Dots} gap={20} size={1.2} />
              <MiniMap pannable zoomable nodeColor={(n) => (n.type === 'lane' ? 'transparent' : 'var(--colorBrandStroke2)')} />
              <Controls />
            </ReactFlow>
          </div>
          <div className={s.legend}>
            <Text size={200}>{L('Lanes:', 'المسارات:', lang)} {lanesOf(def.journey).map((l) => t(l.label, lang)).join(' · ')}</Text>
            <Text size={200}>{L('Dashed = default path · animated = loop back', 'متقطع = افتراضي · متحرك = رجوع', lang)}</Text>
          </div>
          <div className={s.issues}>
            <IssueList issues={issues} lang={lang} onPick={pick} />
          </div>
        </div>
        <aside className={s.inspector} aria-label={L('Inspector', 'الخصائص', lang)}>
          {selection?.kind === 'statuses' ? (
            <StatusPanel
              def={root}
              update={rootUpdate}
              lang={lang}
              focusId={selection.focus}
              onSelectStep={(id, sub) => openScope(sub, id)}
              onClose={() => setSelection(undefined)}
            />
          ) : selection?.kind === 'subprocesses' ? (
            <SubProcessPanel
              def={root}
              update={rootUpdate}
              lang={lang}
              onEdit={(id) => openScope(id)}
              onSelectStep={(id, sub) => openScope(sub, id)}
              onClose={() => setSelection(undefined)}
            />
          ) : selectedStep ? (
            <StepInspector
              key={selectedStep.id}
              def={def}
              step={selectedStep}
              update={update}
              catalog={catalog}
              lang={lang}
              issues={issuesFor(issues, { stepId: selectedStep.id })}
              onSelectTransition={(id) => setSelection({ kind: 'transition', id })}
              onRenamed={(id) => setSelection({ kind: 'step', id })}
              onDeleted={() => setSelection(undefined)}
              onManageStatuses={(focus) => setSelection({ kind: 'statuses', focus })}
              onManageSubProcesses={(id) => (id ? openScope(id) : setSelection({ kind: 'subprocesses' }))}
            />
          ) : selectedTransition ? (
            <TransitionInspector
              key={selectedTransition.id}
              def={def}
              transition={selectedTransition}
              update={update}
              catalog={catalog}
              lang={lang}
              issues={issuesFor(issues, { transitionId: selectedTransition.id })}
              onSelectStep={(id) => setSelection({ kind: 'step', id })}
              onDeleted={() => setSelection(undefined)}
            />
          ) : (
            <EmptyState icon={<CursorClickRegular />} title={L('Nothing selected', 'لا يوجد تحديد', lang)}>
              {L('Select a step or transition, or add a step.', 'اختر خطوة أو انتقالاً، أو أضف خطوة.', lang)}
            </EmptyState>
          )}
        </aside>
      </div>
    </>
  );
}
