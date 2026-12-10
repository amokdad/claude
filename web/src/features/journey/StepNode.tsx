import { Handle, Position, type NodeProps, type Node } from '@xyflow/react';
import { makeStyles, mergeClasses, Text, tokens } from '@fluentui/react-components';
import type { StepNodeData } from './toFlow';

const useStyles = makeStyles({
  task: {
    width: '160px',
    padding: '8px 12px',
    borderRadius: tokens.borderRadiusMedium,
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    background: tokens.colorNeutralBackground1,
    boxShadow: tokens.shadow4,
    display: 'flex',
    flexDirection: 'column',
  },
  gateway: {
    width: '56px',
    height: '56px',
    transform: 'rotate(45deg)',
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    background: tokens.colorNeutralBackground1,
    display: 'flex',
    alignItems: 'center',
    justifyContent: 'center',
  },
  gatewayLabel: { transform: 'rotate(-45deg)', fontSize: '18px' },
  end: { borderRadius: '20px', textAlign: 'center' },
  meta: { color: tokens.colorNeutralForeground3 },
  selected: { outline: `2px solid ${tokens.colorBrandStroke1}` },
});

const GATEWAY_SYMBOL: Record<string, string> = { decision: '×', parallelSplit: '+', parallelJoin: '+' };

export function StepNode({ data, selected }: NodeProps<Node<StepNodeData>>) {
  const s = useStyles();
  const { step, label } = data;
  const symbol = GATEWAY_SYMBOL[step.type];

  return (
    <>
      <Handle type="target" position={Position.Left} />
      {symbol ? (
        <div className={mergeClasses(s.gateway, selected && s.selected)} title={label}>
          <span className={s.gatewayLabel}>{symbol}</span>
        </div>
      ) : (
        <div className={mergeClasses(s.task, step.type === 'end' && s.end, selected && s.selected)}>
          <Text weight="semibold" size={300}>
            {label}
          </Text>
          {step.type !== 'end' && (
            <Text size={100} className={s.meta}>
              {step.type} · {step.channel ?? 'system'}
            </Text>
          )}
        </div>
      )}
      <Handle type="source" position={Position.Right} />
    </>
  );
}
