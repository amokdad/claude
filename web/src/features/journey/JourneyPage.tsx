import { useMemo, useState } from 'react';
import { Background, Controls, MiniMap, ReactFlow, type NodeTypes } from '@xyflow/react';
import '@xyflow/react/dist/style.css';
import { makeStyles, Text, tokens } from '@fluentui/react-components';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { t } from '@/shared/i18n';
import { toFlow } from './toFlow';
import { StepNode } from './StepNode';

const nodeTypes: NodeTypes = { step: StepNode };

const useStyles = makeStyles({
  layout: { display: 'grid', gridTemplateColumns: '1fr 300px', gap: tokens.spacingHorizontalM, minHeight: '560px' },
  canvas: { border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusLarge, height: '560px' },
  inspector: { border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusLarge, padding: tokens.spacingHorizontalM, display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS },
});

/**
 * Journey canvas. Owned by the Journey workstream.
 * Scaffold: renders steps/transitions read-only from the shared definition; editing, lanes,
 * outcome routing and the step inspector are to be built here.
 */
export function JourneyPage() {
  const s = useStyles();
  const { definition, lang } = useDefinition();
  const { nodes, edges } = useMemo(() => toFlow(definition, lang), [definition, lang]);
  const [selectedId, setSelectedId] = useState<string | undefined>(definition.journey.startStepId);
  const selected = definition.journey.steps.find((x) => x.id === selectedId);

  return (
    <>
      <PageHeader title={lang === 'ar' ? 'الرحلة' : 'Journey'} subtitle={`${definition.journey.steps.length} steps · ${definition.journey.transitions.length} transitions`} stub />
      <div className={s.layout}>
        <div className={s.canvas} data-testid="journey-canvas">
          <ReactFlow nodes={nodes} edges={edges} nodeTypes={nodeTypes} fitView onNodeClick={(_, n) => setSelectedId(n.id)}>
            <Background />
            <MiniMap pannable zoomable />
            <Controls />
          </ReactFlow>
        </div>
        <aside className={s.inspector}>
          {selected ? (
            <>
              <Text weight="semibold" size={400}>{t(selected.name, lang)}</Text>
              <Text size={200}>{selected.type} · {selected.channel ?? 'system'}</Text>
              <Text>{t(selected.description, lang)}</Text>
              {selected.outcomes?.map((o) => (
                <Text key={o.id} size={200}>→ {t(o.label, lang)}</Text>
              ))}
            </>
          ) : (
            <Text>Select a step</Text>
          )}
        </aside>
      </div>
    </>
  );
}
