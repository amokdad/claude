import type { Node, NodeProps } from '@xyflow/react';
import { makeStyles, Text, tokens } from '@fluentui/react-components';
import type { LaneNodeData } from './toFlow';

const useStyles = makeStyles({
  lane: {
    width: '100%',
    height: '100%',
    boxSizing: 'border-box',
    borderBlockEndWidth: '1px',
    borderBlockEndStyle: 'dashed',
    borderBlockEndColor: tokens.colorNeutralStroke2,
    pointerEvents: 'none',
    paddingInlineStart: tokens.spacingHorizontalS,
    paddingBlockStart: tokens.spacingVerticalXS,
  },
  portal: { background: 'rgba(15, 108, 189, 0.04)' },
  backoffice: { background: 'rgba(92, 46, 145, 0.04)' },
  system: { background: 'rgba(0, 0, 0, 0.025)' },
  label: { color: tokens.colorNeutralForeground3, textTransform: 'uppercase', letterSpacing: '0.04em' },
});

/** Swimlane band. Dropping a step inside it sets the step's channel. */
export function LaneNode({ data }: NodeProps<Node<LaneNodeData>>) {
  const s = useStyles();
  return (
    <div className={`${s.lane} ${s[data.channel]}`} data-testid={`lane-${data.channel}`}>
      <Text size={100} weight="semibold" className={s.label}>
        {data.label}
      </Text>
    </div>
  );
}
