import { Button, Tooltip } from '@fluentui/react-components';
import { SparkleFilled } from '@fluentui/react-icons';
import { useDefinition } from '@/state/DefinitionContext';
import { useAi } from './AiContext';
import { S, tr } from './strings';

/** Header entry point. Renders nothing unless AI is configured, so the designer looks the same without AI. */
export function AskAiButton() {
  const { enabled, openPanel, panelOpen, closePanel } = useAi();
  const { lang } = useDefinition();
  if (!enabled) return null;
  return (
    <Tooltip content={tr(S.intro, lang)} relationship="description">
      <Button
        appearance={panelOpen ? 'primary' : 'subtle'}
        icon={<SparkleFilled />}
        onClick={() => (panelOpen ? closePanel() : openPanel())}
      >
        {tr(S.ask, lang)}
      </Button>
    </Tooltip>
  );
}
