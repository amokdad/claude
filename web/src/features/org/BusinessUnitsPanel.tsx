import { useState } from 'react';
import { Button, Card, Dropdown, Field, Input, makeStyles, Option, Text, tokens } from '@fluentui/react-components';
import { AddRegular } from '@fluentui/react-icons';
import { useDefinition } from '@/state/DefinitionContext';
import type { Lang } from '@/shared/i18n';
import type { OrgDirectory } from '../data/dataverseApi';
import { addBusinessUnit, buTree, type BuNode } from './orgModel';
import { ModeBadge, useOrgStyles } from './shared';

const useStyles = makeStyles({
  tree: { listStyle: 'none', margin: 0, paddingInlineStart: tokens.spacingHorizontalL, display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXS },
  rootTree: { paddingInlineStart: 0 },
  node: { borderInlineStartWidth: '1px', borderInlineStartStyle: 'solid', borderInlineStartColor: tokens.colorNeutralStroke2, paddingInlineStart: tokens.spacingHorizontalS },
});

function Node({ node, lang, directory }: { node: BuNode; lang: Lang; directory?: OrgDirectory }) {
  const s = useStyles();
  const o = useOrgStyles();
  const missing =
    node.bu.mode === 'bound' && !!directory && !directory.businessUnits.some((b) => (node.bu.dataverseId ? b.id === node.bu.dataverseId : b.name.toLowerCase() === node.bu.name.toLowerCase()));
  return (
    <li className={s.node}>
      <div className={o.row}>
        <Text weight="semibold">{node.bu.name}</Text>
        <ModeBadge mode={node.bu.mode} lang={lang} missing={missing} />
        {node.teams.length > 0 && <Text size={200} className={o.muted}>{node.teams.map((t) => t.name).join(', ')}</Text>}
      </div>
      {node.children.length > 0 && (
        <ul className={s.tree}>
          {node.children.map((c) => (
            <Node key={c.bu.id} node={c} lang={lang} directory={directory} />
          ))}
        </ul>
      )}
    </li>
  );
}

export function BusinessUnitsPanel({ directory }: { directory?: OrgDirectory }) {
  const s = useStyles();
  const o = useOrgStyles();
  const { definition, update, lang } = useDefinition();
  const ar = lang === 'ar';
  const bus = definition.org?.businessUnits ?? [];
  const [name, setName] = useState('');
  const [parent, setParent] = useState<string | undefined>(bus[0]?.id);

  return (
    <Card className={o.card}>
      <Text as="h2" size={400} weight="semibold">
        {ar ? 'وحدات العمل' : 'Business units'}
      </Text>
      <ul className={`${s.tree} ${s.rootTree}`} aria-label={ar ? 'وحدات العمل' : 'Business units'}>
        {buTree(definition).map((n) => (
          <Node key={n.bu.id} node={n} lang={lang} directory={directory} />
        ))}
      </ul>
      <Text size={200} className={o.muted}>
        {ar
          ? 'السجلات مملوكة للفريق المسند إليه، لذا يُطبّق أمان وحدة العمل تلقائياً.'
          : 'Records are owned by the assigned team, so business-unit security applies automatically.'}
      </Text>
      <div className={o.form}>
        <Field label={ar ? 'وحدة عمل جديدة' : 'New business unit'}>
          <Input size="small" value={name} onChange={(_, d) => setName(d.value)} />
        </Field>
        <Field label={ar ? 'الوحدة الأم' : 'Parent'}>
          <Dropdown size="small" value={bus.find((b) => b.id === parent)?.name ?? ''} selectedOptions={parent ? [parent] : []} onOptionSelect={(_, d) => setParent(d.optionValue)}>
            {bus.map((b) => (
              <Option key={b.id} value={b.id}>
                {b.name}
              </Option>
            ))}
          </Dropdown>
        </Field>
        <Button
          size="small"
          icon={<AddRegular />}
          disabled={!name.trim() || bus.some((b) => b.name.toLowerCase() === name.trim().toLowerCase())}
          onClick={() => {
            update((d) => addBusinessUnit(d, name.trim(), parent));
            setName('');
          }}
        >
          {ar ? 'إضافة' : 'Add'}
        </Button>
      </div>
    </Card>
  );
}
