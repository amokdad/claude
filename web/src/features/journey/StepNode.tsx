import { Handle, Position, type NodeProps, type Node } from '@xyflow/react';
import { Badge, makeStyles, mergeClasses, Text, tokens } from '@fluentui/react-components';
import { t } from '@/shared/i18n';
import type { StepNodeData } from './toFlow';

const useStyles = makeStyles({
  task: {
    width: '170px',
    padding: '8px 12px',
    borderRadius: tokens.borderRadiusMedium,
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    background: tokens.colorNeutralBackground1,
    boxShadow: tokens.shadow4,
    display: 'flex',
    flexDirection: 'column',
    gap: '2px',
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
  gatewayCaption: { position: 'absolute', top: '62px', insetInlineStart: '-30px', width: '116px', textAlign: 'center' },
  end: { borderRadius: '20px', textAlign: 'center' },
  start: { borderInlineStartWidth: '4px', borderInlineStartColor: tokens.colorPaletteGreenBorder2 },
  meta: { color: tokens.colorNeutralForeground3 },
  outcomes: { display: 'flex', flexWrap: 'wrap', gap: '2px', marginBlockStart: '4px' },
  selected: { outline: `2px solid ${tokens.colorBrandStroke1}` },
  error: { border: `2px solid ${tokens.colorPaletteRedBorder2}` },
  warning: { border: `2px solid ${tokens.colorPaletteMarigoldBorder2}` },
});

const GATEWAY_SYMBOL: Record<string, string> = { decision: '×', parallelSplit: '+', parallelJoin: '+' };
const OUTCOME_COLOR = { positive: 'success', negative: 'danger', neutral: 'informative' } as const;

export function StepNode({ data, selected }: NodeProps<Node<StepNodeData>>) {
  const s = useStyles();
  const { step, label, isStart, severity, lang } = data;
  const symbol = GATEWAY_SYMBOL[step.type];
  const sev = severity === 'error' ? s.error : severity === 'warning' ? s.warning : undefined;
  const joinMode = step.type === 'parallelJoin' && step.join ? ` · ${step.join.mode}${step.join.mode === 'quorum' ? ` ${step.join.quorum ?? '?'}` : ''}` : '';

  return (
    <div data-testid={`step-${step.id}`} style={{ position: 'relative' }}>
      <Handle type="target" position={Position.Left} />
      {symbol ? (
        <>
          <div className={mergeClasses(s.gateway, sev, selected && s.selected)} title={label}>
            <span className={s.gatewayLabel}>{symbol}</span>
          </div>
          <Text size={100} className={s.gatewayCaption}>
            {label}
            {joinMode}
          </Text>
        </>
      ) : (
        <div className={mergeClasses(s.task, step.type === 'end' && s.end, isStart && s.start, sev, selected && s.selected)}>
          <Text weight="semibold" size={300}>
            {label}
          </Text>
          {step.type !== 'end' && (
            <Text size={100} className={s.meta}>
              {step.type} · {step.channel ?? 'system'}
              {step.loop ? ` · ↻≤${step.loop.maxIterations}` : ''}
            </Text>
          )}
          {!!step.outcomes?.length && step.type !== 'end' && (
            <div className={s.outcomes}>
              {step.outcomes.map((o) => (
                <Badge key={o.id} size="small" appearance="tint" color={OUTCOME_COLOR[o.style ?? 'neutral']}>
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
