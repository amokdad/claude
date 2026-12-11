import type { Node, NodeProps } from '@xyflow/react';
import { makeStyles, mergeClasses, Text, tokens } from '@fluentui/react-components';
import { BotRegular, BuildingRegular, GlobeRegular } from '@fluentui/react-icons';
import type { LaneNodeData } from './toFlow';

const useStyles = makeStyles({
  lane: {
    width: '100%',
    height: '100%',
    boxSizing: 'border-box',
    borderBlockEndWidth: '1px',
    borderBlockEndStyle: 'solid',
    borderBlockEndColor: tokens.colorNeutralStroke3,
    pointerEvents: 'none',
    paddingInlineStart: tokens.spacingHorizontalM,
    paddingBlockStart: tokens.spacingVerticalS,
    position: 'relative',
    '::before': { content: '""', position: 'absolute', inset: 0, zIndex: -1 },
  },
  // Theme-aware subtle fills: light tints by day, deep tones at night.
  portal: { '::before': { background: tokens.colorBrandBackground2, opacity: 0.55 } },
  backoffice: { '::before': { background: tokens.colorPaletteBerryBackground1, opacity: 0.55 } },
  system: { '::before': { background: tokens.colorNeutralBackground2, opacity: 0.8 } },
  label: {
    display: 'inline-flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalXS,
    paddingBlock: '2px',
    paddingInline: tokens.spacingHorizontalS,
    borderRadius: tokens.borderRadiusCircular,
    background: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    color: tokens.colorNeutralForeground2,
    position: 'relative',
  },
  portalIcon: { color: tokens.colorBrandForeground1 },
  backofficeIcon: { color: tokens.colorPaletteBerryForeground1 },
  systemIcon: { color: tokens.colorNeutralForeground3 },
});

const ICON = { portal: GlobeRegular, backoffice: BuildingRegular, system: BotRegular } as const;

/** Swimlane band. Dropping a step inside it sets the step's channel. */
export function LaneNode({ data }: NodeProps<Node<LaneNodeData>>) {
  const s = useStyles();
  const Icon = ICON[data.channel] ?? BotRegular;
  return (
    <div className={mergeClasses(s.lane, s[data.channel])} data-testid={`lane-${data.channel}`}>
      <Text size={200} weight="semibold" className={s.label}>
        <Icon className={s[`${data.channel}Icon` as const]} />
        {data.label}
      </Text>
    </div>
  );
}
