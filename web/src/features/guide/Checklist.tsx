import { Badge, Button, Checkbox, makeStyles, mergeClasses, Text, tokens, Tooltip } from '@fluentui/react-components';
import { CheckmarkCircleFilled, CircleRegular, ErrorCircleRegular, SparkleRegular } from '@fluentui/react-icons';
import { useLocation, useNavigate } from 'react-router';
import { useDefinition } from '@/state/DefinitionContext';
import { useAi } from '@/features/ai/AiContext';
import type { CheckItem } from './checks';
import type { WizardStep } from './steps';
import { useGuide } from './GuideContext';
import { G, tr } from './strings';

const useStyles = makeStyles({
  list: { listStyle: 'none', margin: 0, padding: 0, display: 'flex', flexDirection: 'column', gap: '2px' },
  row: {
    display: 'flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalS,
    minHeight: '32px',
    paddingInline: tokens.spacingHorizontalXS,
    borderRadius: tokens.borderRadiusMedium,
    ':hover': { background: tokens.colorSubtleBackgroundHover },
  },
  icon: { fontSize: '18px', flexShrink: 0, display: 'inline-flex' },
  done: { color: tokens.colorPaletteGreenForeground1 },
  required: { color: tokens.colorPaletteRedForeground1 },
  open: { color: tokens.colorNeutralForeground3 },
  text: { flex: 1, minWidth: 0 },
  doneText: { color: tokens.colorNeutralForeground3 },
  actions: { display: 'flex', alignItems: 'center', gap: '2px', flexShrink: 0 },
  ack: { flex: 1, minWidth: 0 },
});

/** The checklist of one stage: what is done, what is missing, and a one-click way to fix it. */
export function Checklist({ step, items, onNavigate }: { step: WizardStep; items: CheckItem[]; onNavigate?: () => void }) {
  const s = useStyles();
  const { lang } = useDefinition();
  const { acks, toggleAck } = useGuide();
  const ai = useAi();
  const navigate = useNavigate();
  const location = useLocation();
  const here = `${location.pathname}${location.search}`;

  return (
    <ul className={s.list}>
      {items.map((i) => {
        const target = i.to ?? `/${step.route}`;
        const icon = i.done ? (
          <CheckmarkCircleFilled className={mergeClasses(s.icon, s.done)} aria-label={tr(G.done, lang)} />
        ) : i.required ? (
          <ErrorCircleRegular className={mergeClasses(s.icon, s.required)} aria-label={tr(G.required, lang)} />
        ) : (
          <CircleRegular className={mergeClasses(s.icon, s.open)} aria-label={tr(G.recommended, lang)} />
        );
        return (
          <li key={i.id} className={s.row} data-item={i.id} data-done={i.done || undefined}>
            {i.ack ? (
              <Checkbox className={s.ack} checked={acks.has(i.ack)} onChange={() => toggleAck(i.ack!)} label={tr(i.label, lang)} />
            ) : (
              <>
                {icon}
                <Text size={300} className={mergeClasses(s.text, i.done && s.doneText)}>
                  {tr(i.label, lang)}
                </Text>
              </>
            )}
            <span className={s.actions}>
              {!i.done && i.detail && (
                <Badge appearance="tint" color={i.required ? 'danger' : 'warning'} size="small">
                  {tr(i.detail, lang)}
                </Badge>
              )}
              {!i.done && !i.required && !i.ack && (
                <Badge appearance="outline" color="informative" size="small">
                  {tr(G.optional, lang)}
                </Badge>
              )}
              {!i.done && !i.ack && ai.enabled && (
                <Tooltip content={tr(G.askAiItem, lang)} relationship="label">
                  <Button
                    size="small"
                    appearance="subtle"
                    icon={<SparkleRegular />}
                    onClick={() => {
                      onNavigate?.();
                      ai.openPanel({ prompt: tr(i.label, lang), page: step.ai.page });
                    }}
                  />
                </Tooltip>
              )}
              {!i.done && target !== here && (
                <Button
                  size="small"
                  appearance="transparent"
                  onClick={() => {
                    onNavigate?.();
                    navigate(target);
                  }}
                >
                  {tr(i.ack ? G.open : G.fix, lang)}
                </Button>
              )}
            </span>
          </li>
        );
      })}
    </ul>
  );
}
