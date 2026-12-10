import { useMemo } from 'react';
import { Background, Controls, Handle, Position, ReactFlow, type NodeProps, type NodeTypes, type Node } from '@xyflow/react';
import '@xyflow/react/dist/style.css';
import { makeStyles, mergeClasses, tokens } from '@fluentui/react-components';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import type { Lang } from '@/shared/i18n';
import { toPathFlow, type PathHighlight, type PathNodeData } from './pathFlow';

const useStyles = makeStyles({
  node: {
    padding: `${tokens.spacingVerticalXS} ${tokens.spacingHorizontalS}`,
    borderRadius: tokens.borderRadiusMedium,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    background: tokens.colorNeutralBackground1,
    color: tokens.colorNeutralForeground3,
    fontSize: tokens.fontSizeBase200,
    maxWidth: '140px',
    textAlign: 'center',
  },
  onPath: {
    border: `2px solid ${tokens.colorBrandStroke1}`,
    background: tokens.colorBrandBackground2,
    color: tokens.colorNeutralForeground1,
    fontWeight: tokens.fontWeightSemibold,
  },
  selected: { boxShadow: `0 0 0 3px ${tokens.colorPaletteYellowBorderActive}` },
  gateway: { borderRadius: tokens.borderRadiusCircular },
  canvas: {
    height: '320px',
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusLarge,
    '& .sim-taken path': { stroke: tokens.colorBrandStroke1 },
  },
});

function PathStepNode({ data }: NodeProps<Node<PathNodeData>>) {
  const s = useStyles();
  const gateway = data.type === 'decision' || data.type === 'parallelSplit' || data.type === 'parallelJoin';
  return (
    <div
      className={mergeClasses(s.node, data.onPath && s.onPath, data.selected && s.selected, gateway && s.gateway)}
      data-onpath={data.onPath ? 'true' : 'false'}
    >
      <Handle type="target" position={Position.Left} />
      {data.label}
      <Handle type="source" position={Position.Right} />
    </div>
  );
}

const nodeTypes: NodeTypes = { pathStep: PathStepNode };

export function PathMap({ definition, lang, highlight }: { definition: ServiceDefinition; lang: Lang; highlight: PathHighlight }) {
  const s = useStyles();
  const { nodes, edges } = useMemo(() => toPathFlow(definition, lang, highlight), [definition, lang, highlight]);
  return (
    <div className={s.canvas} data-testid="sim-path-map">
      <ReactFlow nodes={nodes} edges={edges} nodeTypes={nodeTypes} fitView nodesConnectable={false} proOptions={{ hideAttribution: true }}>
        <Background />
        <Controls showInteractive={false} />
      </ReactFlow>
    </div>
  );
}
