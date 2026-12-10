import { Button, Select, Switch } from '@fluentui/react-components';
import { AddRegular, DeleteRegular } from '@fluentui/react-icons';
import type { ActionInvocation, ServiceAction } from '@/generated/serviceDefinition';
import type { Lang } from '@/shared/i18n';
import { ConditionBuilder } from './ConditionBuilder';
import type { FieldRef } from './conditions';
import { useInspectorStyles } from './controls';
import { L } from './labels';

/** Ordered list of action invocations (onEnter / onExit / on a transition), each optionally conditional. */
export function ActionsEditor({
  value,
  onChange,
  actions,
  catalog,
  lang,
  label,
}: {
  value: ActionInvocation[] | undefined;
  onChange: (v: ActionInvocation[] | undefined) => void;
  actions: ServiceAction[];
  catalog: FieldRef[];
  lang: Lang;
  label: string;
}) {
  const s = useInspectorStyles();
  const list = value ?? [];
  const set = (next: ActionInvocation[]) => onChange(next.length ? next : undefined);
  const setAt = (i: number, patch: Partial<ActionInvocation>) => set(list.map((x, j) => (j === i ? { ...x, ...patch } : x)));

  return (
    <div className={s.card} aria-label={label} role="group">
      {list.map((inv, i) => (
        <div key={i} className={s.card} data-testid="action-invocation">
          <div className={s.row}>
            <Select
              className={s.grow}
              size="small"
              aria-label={L('Action', 'الإجراء', lang)}
              value={inv.actionId}
              onChange={(_, d) => setAt(i, { actionId: d.value })}
            >
              {!actions.some((a) => a.id === inv.actionId) && <option value={inv.actionId}>{inv.actionId} (?)</option>}
              {actions.map((a) => (
                <option key={a.id} value={a.id}>
                  {a.name ?? a.id} · {a.type}
                </option>
              ))}
            </Select>
            <Switch
              label={L('Only if', 'فقط إذا', lang)}
              checked={!!inv.when}
              onChange={(_, d) => setAt(i, { when: d.checked ? { op: 'and', conditions: [] } : undefined })}
            />
            <Button size="small" appearance="subtle" icon={<DeleteRegular />} aria-label={L('Remove action', 'حذف الإجراء', lang)} onClick={() => set(list.filter((_, j) => j !== i))} />
          </div>
          {inv.when && <ConditionBuilder value={inv.when} onChange={(c) => setAt(i, { when: c })} catalog={catalog} lang={lang} />}
        </div>
      ))}
      <div className={s.row}>
        <Button
          size="small"
          icon={<AddRegular />}
          disabled={actions.length === 0}
          onClick={() => set([...list, { actionId: actions[0].id }])}
        >
          {label}
        </Button>
      </div>
    </div>
  );
}
