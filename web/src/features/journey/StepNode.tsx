import type { ReactElement } from 'react';
import { Handle, Position, type NodeProps, type Node } from '@xyflow/react';
import { Badge, makeStyles, mergeClasses, shorthands, Text, tokens } from '@fluentui/react-components';
import {
  AlertRegular,
  BotRegular,
  CheckmarkCircleRegular,
  FlagRegular,
  FlowRegular,
  PaymentRegular,
  PlayCircleRegular,
  TaskListLtrRegular,
  TimerRegular,
  ArrowRepeatAllRegular,
} from '@fluentui/react-icons';
import { t } from '@/shared/i18n';
import type { StepNodeData } from './toFlow';

const useStyles = makeStyles({
  task: {
    position: 'relative',
    width: '176px',
    boxSizing: 'border-box',
    paddingBlock: '10px',
    paddingInline: '12px',
    borderRadius: tokens.borderRadiusLarge,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    background: tokens.colorNeutralBackground1,
    boxShadow: tokens.shadow4,
    display: 'flex',
    flexDirection: 'column',
    gap: '6px',
    overflow: 'hidden',
    transitionProperty: 'box-shadow, border-color',
    transitionDuration: tokens.durationFaster,
    ':hover': { boxShadow: tokens.shadow8, ...shorthands.borderColor(tokens.colorNeutralStroke1) },
    '::before': { content: '""', position: 'absolute', insetBlock: 0, insetInlineStart: 0, width: '3px' },
  },
  portal: { '::before': { background: tokens.colorBrandBackground } },
  backoffice: { '::before': { background: tokens.colorPaletteBerryBorderActive } },
  system: { '::before': { background: tokens.colorNeutralForeground4 } },
  head: { display: 'flex', alignItems: 'flex-start', gap: tokens.spacingHorizontalS },
  chip: {
    display: 'grid',
    placeItems: 'center',
    width: '26px',
    height: '26px',
    flexShrink: 0,
    borderRadius: tokens.borderRadiusMedium,
    fontSize: '16px',
  },
  chipportal: { background: tokens.colorBrandBackground2, color: tokens.colorBrandForeground1 },
  chipbackoffice: { background: tokens.colorPaletteBerryBackground1, color: tokens.colorPaletteBerryForeground1 },
  chipsystem: { background: tokens.colorNeutralBackground3, color: tokens.colorNeutralForeground2 },
  title: { lineHeight: tokens.lineHeightBase300, overflowWrap: 'anywhere' },
  gateway: {
    width: '48px',
    height: '48px',
    transform: 'rotate(45deg)',
    borderRadius: tokens.borderRadiusMedium,
    border: `1px solid ${tokens.colorBrandStroke2}`,
    background: tokens.colorBrandBackground2,
    boxShadow: tokens.shadow4,
    display: 'flex',
    alignItems: 'center',
    justifyContent: 'center',
    color: tokens.colorBrandForeground1,
    marginBlock: '4px',
    marginInline: '4px',
  },
  gatewayLabel: { transform: 'rotate(-45deg)', fontSize: '22px', fontWeight: tokens.fontWeightSemibold, lineHeight: 1 },
  gatewayCaption: {
    position: 'absolute',
    top: '64px',
    insetInlineStart: '-36px',
    width: '128px',
    textAlign: 'center',
    color: tokens.colorNeutralForeground2,
    fontWeight: tokens.fontWeightSemibold,
  },
  end: {
    width: '150px',
    borderRadius: tokens.borderRadiusCircular,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    paddingBlock: '8px',
    background: tokens.colorNeutralBackground3,
    boxShadow: 'none',
    '::before': { display: 'none' },
  },
  endIcon: { color: tokens.colorNeutralForeground3, fontSize: '16px' },
  start: { ...shorthands.borderColor(tokens.colorPaletteGreenBorder2) },
  startTag: { color: tokens.colorPaletteGreenForeground1, fontWeight: tokens.fontWeightSemibold },
  meta: { color: tokens.colorNeutralForeground3, display: 'flex', alignItems: 'center', gap: '4px', flexWrap: 'wrap' },
  outcomes: { display: 'flex', flexWrap: 'wrap', gap: '4px' },
  selected: { outline: `2px solid ${tokens.colorBrandStroke1}`, outlineOffset: '2px' },
  error: { ...shorthands.borderColor(tokens.colorPaletteRedBorder2), boxShadow: `0 0 0 1px ${tokens.colorPaletteRedBorder2}` },
  warning: { ...shorthands.borderColor(tokens.colorPaletteMarigoldBorder2), boxShadow: `0 0 0 1px ${tokens.colorPaletteMarigoldBorder2}` },
});

const GATEWAY_SYMBOL: Record<string, string> = { decision: '×', parallelSplit: '+', parallelJoin: '+' };
const OUTCOME_COLOR = { positive: 'success', negative: 'danger', neutral: 'informative' } as const;
const TYPE_ICON: Record<string, ReactElement> = {
  task: <TaskListLtrRegular />,
  approval: <CheckmarkCircleRegular />,
  payment: <PaymentRegular />,
  automated: <BotRegular />,
  timer: <TimerRegular />,
  notification: <AlertRegular />,
  subProcess: <FlowRegular />,
  start: <PlayCircleRegular />,
};

export function StepNode({ data, selected }: NodeProps<Node<StepNodeData>>) {
  const s = useStyles();
  const { step, label, isStart, severity, lang } = data;
  const symbol = GATEWAY_SYMBOL[step.type];
  const sev = severity === 'error' ? s.error : severity === 'warning' ? s.warning : undefined;
  const joinMode = step.type === 'parallelJoin' && step.join ? ` · ${step.join.mode}${step.join.mode === 'quorum' ? ` ${step.join.quorum ?? '?'}` : ''}` : '';
  const lane = (step.channel ?? 'system') as 'portal' | 'backoffice' | 'system';
  const chip = s[`chip${lane}` as const] ?? s.chipsystem;

  return (
    <div data-testid={`step-${step.id}`} style={{ position: 'relative' }}>
      <Handle type="target" position={Position.Left} />
      {symbol ? (
        <>
          <div className={mergeClasses(s.gateway, sev, selected && s.selected)} title={label}>
            <span className={s.gatewayLabel}>{symbol}</span>
          </div>
          <Text size={200} className={s.gatewayCaption}>
            {label}
            {joinMode}
          </Text>
        </>
      ) : step.type === 'end' ? (
        <div className={mergeClasses(s.task, s.end, sev, selected && s.selected)}>
          <FlagRegular className={s.endIcon} />
          <Text weight="semibold" size={300}>
            {label}
          </Text>
        </div>
      ) : (
        <div className={mergeClasses(s.task, s[lane], isStart && s.start, sev, selected && s.selected)}>
          <div className={s.head}>
            <span className={mergeClasses(s.chip, chip)} aria-hidden="true">
              {TYPE_ICON[step.type] ?? <TaskListLtrRegular />}
            </span>
            <Text weight="semibold" size={300} className={s.title}>
              {label}
            </Text>
          </div>
          <Text size={100} className={s.meta}>
            {isStart && <span className={s.startTag}>{lang === 'ar' ? 'البداية ·' : 'Start ·'}</span>}
            {step.type} · {step.channel ?? 'system'}
            {step.loop && (
              <>
                {' · '}
                <ArrowRepeatAllRegular aria-label="loop" />≤{step.loop.maxIterations}
              </>
            )}
          </Text>
          {!!step.outcomes?.length && (
            <div className={s.outcomes}>
              {step.outcomes.map((o) => (
                <Badge key={o.id} size="small" shape="rounded" appearance="tint" color={OUTCOME_COLOR[o.style ?? 'neutral']}>
                  {t(o.label, lang)}
                </Badge>
              ))}
            </div>
          )}
        </div>
      )}
      <Handle type="source" position={Position.Right} />
    </div>
  );
}
