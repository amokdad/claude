import { Button, Checkbox, Switch, Text } from '@fluentui/react-components';
import { AddRegular, ArrowDownRegular, ArrowUpRegular, DeleteRegular } from '@fluentui/react-icons';
import type { ApprovalMode, ApprovalPolicy, Committee, Level, ServiceDefinition, Step } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import { ConditionBuilder } from './ConditionBuilder';
import type { FieldRef } from './conditions';
import { LocalizedInput, NumberField, PickField, Section, TextField, useInspectorStyles } from './controls';
import { L } from './labels';
import { createApprovalPolicyForStep, uniqueId, updateStep, upsertApprovalPolicy } from './model';

const MODES: { value: ApprovalMode; en: string; ar: string }[] = [
  { value: 'single', en: 'Single approver', ar: 'معتمد واحد' },
  { value: 'sequential', en: 'Sequential multi-level', ar: 'متعدد المستويات بالتسلسل' },
  { value: 'parallel', en: 'Parallel (all levels at once)', ar: 'متوازي' },
  { value: 'committee', en: 'Committee (quorum)', ar: 'لجنة (نصاب)' },
];

/**
 * Approval configuration for an approval step: picks/creates the policy and edits it in place
 * (mode, levels with thresholds, committee quorum, outcome mapping). Policies live in the shared
 * definition's approvalPolicies and can be reused by several steps.
 */
export function ApprovalEditor({
  def,
  step,
  update,
  catalog,
  lang,
}: {
  def: ServiceDefinition;
  step: Step;
  update: (fn: (d: ServiceDefinition) => ServiceDefinition) => void;
  catalog: FieldRef[];
  lang: Lang;
}) {
  const s = useInspectorStyles();
  const policies = def.approvalPolicies ?? [];
  const policy = policies.find((p) => p.id === step.approvalPolicyId);
  const strategies = (def.assignmentStrategies ?? []).map((a) => ({ value: a.id, label: a.name ?? a.id }));
  const outcomes = (step.outcomes ?? []).map((o) => ({ value: o.id, label: t(o.label, lang) }));
  const sharedBy = policy ? def.journey.steps.filter((x) => x.approvalPolicyId === policy.id && x.id !== step.id).length : 0;

  const setPolicy = (p: ApprovalPolicy) => update((d) => upsertApprovalPolicy(d, p));
  const patch = (x: Partial<ApprovalPolicy>) => policy && setPolicy({ ...policy, ...x });
  const levels = policy?.levels ?? [];
  const setLevels = (next: Level[]) => patch({ levels: next });
  const setLevel = (i: number, x: Partial<Level>) => setLevels(levels.map((l, j) => (j === i ? { ...l, ...x } : l)));
  const committee: Committee = policy?.committee ?? {};
  const setCommittee = (x: Partial<Committee>) => patch({ committee: { ...committee, ...x } });

  return (
    <Section
      title={L('Approval', 'الاعتماد', lang)}
      actions={
        <Button size="small" icon={<AddRegular />} onClick={() => update((d) => createApprovalPolicyForStep(d, step.id))}>
          {L('New policy', 'سياسة جديدة', lang)}
        </Button>
      }
    >
      <PickField
        label={L('Policy', 'السياسة', lang)}
        value={step.approvalPolicyId}
        emptyLabel={L('— none —', '— لا شيء —', lang)}
        options={policies.map((p) => ({ value: p.id, label: p.name ?? p.id }))}
        onChange={(v) => update((d) => updateStep(d, step.id, { approvalPolicyId: v }))}
      />
      {policy && (
        <>
          {sharedBy > 0 && (
            <Text size={200} className={s.hint}>
              {L(`Shared with ${sharedBy} other step(s).`, `مشتركة مع ${sharedBy} خطوة أخرى.`, lang)}
            </Text>
          )}
          <TextField label={L('Policy name', 'اسم السياسة', lang)} value={policy.name} onChange={(v) => patch({ name: v })} />
          <PickField
            label={L('Mode', 'النمط', lang)}
            value={policy.mode}
            options={MODES.map((m) => ({ value: m.value, label: L(m.en, m.ar, lang) }))}
            onChange={(v) => {
              const mode = (v ?? 'single') as ApprovalMode;
              const next: Partial<ApprovalPolicy> = { mode };
              if (mode === 'committee' && !policy.committee) next.committee = { quorumType: 'majority', rejectRule: 'anyReject' };
              if (mode !== 'committee' && !policy.levels?.length)
                next.levels = [{ id: 'l1', name: { en: 'Level 1', ar: 'المستوى 1' }, assignmentStrategyId: strategies[0]?.value ?? '' }];
              if (mode === 'single' && (policy.levels?.length ?? 0) > 1) next.levels = policy.levels!.slice(0, 1);
              patch(next);
            }}
          />

          {policy.mode !== 'committee' && (
            <div className={s.card} role="group" aria-label={L('Levels', 'المستويات', lang)}>
              {levels.map((lvl, i) => (
                <div key={lvl.id} className={s.card} data-testid="approval-level">
                  <div className={s.row}>
                    <Text weight="semibold" className={s.grow}>
                      {L(`Level ${i + 1}`, `المستوى ${i + 1}`, lang)}
                    </Text>
                    {policy.mode === 'sequential' && (
                      <>
                        <Button size="small" appearance="subtle" icon={<ArrowUpRegular />} disabled={i === 0} aria-label={L('Move up', 'لأعلى', lang)}
                          onClick={() => setLevels(swap(levels, i, i - 1))} />
                        <Button size="small" appearance="subtle" icon={<ArrowDownRegular />} disabled={i === levels.length - 1} aria-label={L('Move down', 'لأسفل', lang)}
                          onClick={() => setLevels(swap(levels, i, i + 1))} />
                      </>
                    )}
                    <Button size="small" appearance="subtle" icon={<DeleteRegular />} aria-label={L('Remove level', 'حذف المستوى', lang)}
                      onClick={() => setLevels(levels.filter((_, j) => j !== i))} />
                  </div>
                  <LocalizedInput label={L('Name', 'الاسم', lang)} value={lvl.name} lang={lang} onChange={(v) => setLevel(i, { name: v })} />
                  <PickField
                    label={L('Approver (assignment)', 'المعتمد (الإسناد)', lang)}
                    value={lvl.assignmentStrategyId || undefined}
                    emptyLabel="—"
                    options={strategies}
                    onChange={(v) => setLevel(i, { assignmentStrategyId: v ?? '' })}
                  />
                  <Switch
                    label={L('Only when threshold is met', 'فقط عند تحقق الحد', lang)}
                    checked={!!lvl.when}
                    onChange={(_, d) =>
                      setLevel(i, { when: d.checked ? { op: 'compare', left: catalog.find((f) => f.kind === 'number')?.path ?? '', operator: 'gt', right: '' } : undefined })
                    }
                  />
                  {lvl.when && (
                    <ConditionBuilder value={lvl.when} onChange={(c) => setLevel(i, { when: c })} catalog={catalog} lang={lang} />
                  )}
                </div>
              ))}
              {(policy.mode !== 'single' || levels.length === 0) && (
                <div>
                  <Button
                    size="small"
                    icon={<AddRegular />}
                    onClick={() =>
                      setLevels([
                        ...levels,
                        { id: uniqueId(`l${levels.length + 1}`, levels.map((l) => l.id)), name: { en: `Level ${levels.length + 1}`, ar: `المستوى ${levels.length + 1}` }, assignmentStrategyId: strategies[0]?.value ?? '' },
                      ])
                    }
                  >
                    {L('Add level', 'إضافة مستوى', lang)}
                  </Button>
                </div>
              )}
            </div>
          )}

          {policy.mode === 'committee' && (
            <div className={s.card} role="group" aria-label={L('Committee', 'اللجنة', lang)}>
              <PickField
                label={L('Committee team', 'فريق اللجنة', lang)}
                value={committee.teamId}
                emptyLabel="—"
                options={(def.org?.teams ?? []).map((x) => ({ value: x.id, label: x.name }))}
                onChange={(v) => setCommittee({ teamId: v })}
              />
              <div role="group" aria-label={L('Members', 'الأعضاء', lang)}>
                {(def.org?.users ?? []).map((u) => (
                  <Checkbox
                    key={u.id}
                    label={u.name}
                    checked={committee.memberUserIds?.includes(u.id) ?? false}
                    onChange={(_, d) => {
                      const cur = committee.memberUserIds ?? [];
                      const next = d.checked ? [...cur, u.id] : cur.filter((x) => x !== u.id);
                      setCommittee({ memberUserIds: next.length ? next : undefined });
                    }}
                  />
                ))}
              </div>
              <div className={s.row}>
                <PickField
                  className={s.grow}
                  label={L('Quorum', 'النصاب', lang)}
                  value={committee.quorumType ?? 'majority'}
                  options={[
                    { value: 'majority', label: L('Majority', 'الأغلبية', lang) },
                    { value: 'all', label: L('All members', 'كل الأعضاء', lang) },
                    { value: 'count', label: L('At least N', 'عدد محدد', lang) },
                    { value: 'percent', label: L('At least %', 'نسبة مئوية', lang) },
                  ]}
                  onChange={(v) => setCommittee({ quorumType: v as Committee['quorumType'], quorumValue: v === 'count' || v === 'percent' ? committee.quorumValue : undefined })}
                />
                {(committee.quorumType === 'count' || committee.quorumType === 'percent') && (
                  <NumberField
                    className={s.grow}
                    label={committee.quorumType === 'count' ? 'N' : '%'}
                    value={committee.quorumValue}
                    min={1}
                    max={committee.quorumType === 'percent' ? 100 : undefined}
                    onChange={(v) => setCommittee({ quorumValue: v })}
                  />
                )}
              </div>
              <PickField
                label={L('Reject rule', 'قاعدة الرفض', lang)}
                value={committee.rejectRule ?? 'anyReject'}
                options={[
                  { value: 'anyReject', label: L('Any member rejects', 'رفض أي عضو', lang) },
                  { value: 'quorumReject', label: L('Quorum rejects', 'رفض النصاب', lang) },
                  { value: 'majorityReject', label: L('Majority rejects', 'رفض الأغلبية', lang) },
                ]}
                onChange={(v) => setCommittee({ rejectRule: v as Committee['rejectRule'] })}
              />
              <PickField
                label={L('Chair (casting vote)', 'الرئيس (الصوت المرجح)', lang)}
                value={committee.chairUserId}
                emptyLabel="—"
                options={(def.org?.users ?? []).map((u) => ({ value: u.id, label: u.name }))}
                onChange={(v) => setCommittee({ chairUserId: v })}
              />
            </div>
          )}

          <div className={s.row}>
            <PickField className={s.grow} label={L('Approve →', 'اعتماد ←', lang)} value={policy.approveOutcomeId} emptyLabel="—" options={outcomes} onChange={(v) => patch({ approveOutcomeId: v })} />
            <PickField className={s.grow} label={L('Reject →', 'رفض ←', lang)} value={policy.rejectOutcomeId} emptyLabel="—" options={outcomes} onChange={(v) => patch({ rejectOutcomeId: v })} />
            <PickField className={s.grow} label={L('Return →', 'إعادة ←', lang)} value={policy.returnOutcomeId} emptyLabel="—" options={outcomes} onChange={(v) => patch({ returnOutcomeId: v })} />
          </div>
          <Checkbox label={L('Allow delegation', 'السماح بالتفويض', lang)} checked={!!policy.allowDelegation} onChange={(_, d) => patch({ allowDelegation: !!d.checked || undefined })} />
          <Checkbox
            label={L('Comment required on reject', 'تعليق إلزامي عند الرفض', lang)}
            checked={!!policy.requireCommentOnReject}
            onChange={(_, d) => patch({ requireCommentOnReject: !!d.checked || undefined })}
          />
        </>
      )}
    </Section>
  );
}

function swap<T>(arr: T[], i: number, j: number): T[] {
  const next = [...arr];
  [next[i], next[j]] = [next[j], next[i]];
  return next;
}
