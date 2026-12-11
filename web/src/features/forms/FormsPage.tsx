import { useEffect, useMemo, useState } from 'react';
import {
  Badge,
  Button,
  Field as FluentField,
  Input,
  makeStyles,
  mergeClasses,
  MessageBar,
  MessageBarBody,
  Select,
  Switch,
  Text,
  tokens,
  ToggleButton,
} from '@fluentui/react-components';
import { DocumentAddRegular } from '@fluentui/react-icons';
import type { Form } from '@/generated/serviceDefinition';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { t } from '@/shared/i18n';
import {
  addSection,
  allFields,
  checkForm,
  createFormForStep,
  findField,
  formForStep,
  formSteps,
  insertField,
  existingFields,
  reuseField,
  moveField,
  moveSection,
  newField,
  removeField,
  removeSection,
  renameField,
  updateField,
  updateForm,
  updateSection,
} from './model';
import { FormCanvas, type CanvasCommand } from './FormCanvas';
import { FieldProperties, SectionProperties } from './FieldProperties';
import { PreviewPane } from './preview/PreviewPane';

const useStyles = makeStyles({
  steps: { display: 'flex', gap: tokens.spacingHorizontalXS, flexWrap: 'wrap' },
  formBar: { display: 'flex', gap: tokens.spacingHorizontalM, alignItems: 'end', flexWrap: 'wrap' },
  grid: {
    display: 'grid',
    gridTemplateColumns: 'minmax(380px, 1.1fr) minmax(300px, 0.9fr) minmax(420px, 1.3fr)',
    gap: tokens.spacingHorizontalL,
    alignItems: 'start',
    minHeight: 0,
    overflowX: 'auto',
    // Below ~1600px the three panes get cramped: keep builder and properties side by side, preview underneath.
    '@media (max-width: 1640px)': { gridTemplateColumns: 'minmax(420px, 1.4fr) minmax(300px, 1fr)' },
    '@media (max-width: 1000px)': { gridTemplateColumns: 'minmax(0, 1fr)' },
  },
  preview: { '@media (max-width: 1640px)': { gridColumn: '1 / -1', position: 'static' } },
  pane: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS, minWidth: 0 },
  props: {
    background: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusXLarge,
    boxShadow: tokens.shadow2,
    padding: tokens.spacingHorizontalL,
  },
  sticky: { position: 'sticky', top: 0 },
  empty: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS, alignItems: 'start', padding: tokens.spacingVerticalXL },
  issues: { margin: 0, paddingInlineStart: tokens.spacingHorizontalL, fontSize: tokens.fontSizeBase200 },
  issueButton: { background: 'none', border: 'none', padding: 0, color: 'inherit', cursor: 'pointer', textAlign: 'start', textDecoration: 'underline dotted' },
});

/** Forms designer: per-step form builder with drag and drop, field properties and live previews. */
export function FormsPage() {
  const s = useStyles();
  const { definition, update, lang } = useDefinition();
  const steps = formSteps(definition);
  const [stepId, setStepId] = useState(() => steps.find((x) => x.formId)?.id ?? steps[0]?.id);
  const step = steps.find((x) => x.id === stepId) ?? steps[0];
  const form = formForStep(definition, step);
  const [selectedFieldId, setSelectedFieldId] = useState<string>();
  const [selectedSectionId, setSelectedSectionId] = useState<string>();

  // Reset the selection when switching to another form.
  useEffect(() => {
    setSelectedFieldId(form ? allFields(form)[0]?.id : undefined);
    setSelectedSectionId(form?.sections[0]?.id);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [form?.id]);

  const issues = useMemo(() => (form ? checkForm(definition, form) : []), [definition, form]);
  const totalFields = (definition.forms ?? []).reduce((n, f) => n + allFields(f).length, 0);

  const existing = useMemo(() => (form ? existingFields(definition, form) : []), [definition, form]);

  const editForm = (fn: (f: Form) => Form) => form && update((d) => updateForm(d, form.id, fn));

  const onCommand = (cmd: CanvasCommand) => {
    if (!form) return;
    if (cmd.kind === 'addField') {
      const field = newField(definition, form, cmd.type);
      editForm((f) => insertField(f, cmd.sectionId, cmd.index, field));
      setSelectedFieldId(field.id);
      setSelectedSectionId(cmd.sectionId);
    } else if (cmd.kind === 'addExisting') {
      const source = existing.find((x) => x.key === cmd.key);
      if (!source) return;
      const field = reuseField(form, source.field, cmd.readOnly);
      editForm((f) => insertField(f, cmd.sectionId, cmd.index, field));
      setSelectedFieldId(field.id);
      setSelectedSectionId(cmd.sectionId);
    } else if (cmd.kind === 'moveField') {
      editForm((f) => moveField(f, cmd.fieldId, cmd.sectionId, cmd.index));
    } else {
      editForm((f) => moveSection(f, cmd.from, cmd.to));
    }
  };

  const selected = form && selectedFieldId ? findField(form, selectedFieldId) : undefined;
  const section = form?.sections.find((x) => x.id === selectedSectionId);

  return (
    <>
      <PageHeader
        title={lang === 'ar' ? 'النماذج' : 'Forms'}
        subtitle={`${definition.forms?.length ?? 0} forms · ${totalFields} fields`}
        actions={
          form && (
            <Badge appearance="tint" color={issues.some((i) => i.severity === 'error') ? 'danger' : issues.length ? 'warning' : 'success'}>
              {issues.length ? `${issues.length} issue${issues.length > 1 ? 's' : ''}` : 'No issues'}
            </Badge>
          )
        }
      />

      <div className={s.steps} role="toolbar" aria-label="Journey steps">
        {steps.map((x) => (
          <ToggleButton key={x.id} size="small" shape="circular" checked={x.id === step?.id} onClick={() => setStepId(x.id)}>
            {t(x.name, lang)}
            <Text size={100} style={{ marginInlineStart: 6, opacity: 0.7 }}>
              {x.channel === 'backoffice' ? 'Dynamics' : 'Portal'}
              {x.formId ? '' : ' · no form'}
            </Text>
          </ToggleButton>
        ))}
      </div>

      {!step ? (
        <Text>Add a task, approval or portal step on the Journey tab first.</Text>
      ) : !form ? (
        <div className={s.empty}>
          <Text size={400} weight="semibold">
            {t(step.name, lang)} has no form
          </Text>
          <Text>
            {step.channel === 'backoffice'
              ? 'Create a model-driven form section shown to back-office users on this step.'
              : 'Create a Power Pages multistep form the applicant fills in on this step.'}
          </Text>
          <Button appearance="primary" icon={<DocumentAddRegular />} onClick={() => update((d) => createFormForStep(d, step.id))}>
            Create form
          </Button>
        </div>
      ) : (
        <>
          <div className={s.formBar}>
            <FluentField label="Form name (English)">
              <Input value={form.name.en} onChange={(_, d) => editForm((f) => ({ ...f, name: { ...f.name, en: d.value } }))} />
            </FluentField>
            <FluentField label="Form name (Arabic)">
              <Input dir="rtl" value={form.name.ar ?? ''} onChange={(_, d) => editForm((f) => ({ ...f, name: { ...f.name, ar: d.value } }))} />
            </FluentField>
            <FluentField label="Table">
              <Select value={form.table ?? ''} onChange={(_, d) => editForm((f) => ({ ...f, table: d.value || undefined }))}>
                <option value="">(none)</option>
                {(definition.data?.tables ?? []).map((x) => (
                  <option key={x.logicalName} value={x.logicalName}>
                    {x.logicalName}
                  </option>
                ))}
              </Select>
            </FluentField>
            <FluentField label="Mode">
              <Select value={form.mode ?? 'edit'} onChange={(_, d) => editForm((f) => ({ ...f, mode: d.value as Form['mode'] }))}>
                <option value="create">Create</option>
                <option value="edit">Edit</option>
                <option value="readOnly">Read only</option>
              </Select>
            </FluentField>
            {step.channel !== 'backoffice' && (
              <Switch label="Multistep (one page per section)" checked={!!form.wizard} onChange={(_, d) => editForm((f) => ({ ...f, wizard: d.checked }))} />
            )}
          </div>

          <div className={s.grid}>
            <div className={s.pane}>
              <FormCanvas
                key={form.id}
                form={form}
                lang={lang}
                selectedFieldId={selectedFieldId}
                selectedSectionId={selectedSectionId}
                onSelectField={(id) => {
                  setSelectedFieldId(id);
                  setSelectedSectionId(findField(form, id)?.section.id);
                }}
                onSelectSection={(id) => {
                  setSelectedSectionId(id);
                  setSelectedFieldId(undefined);
                }}
                onAddSection={() => {
                  const next = addSection(form);
                  editForm(() => next);
                  setSelectedSectionId(next.sections[next.sections.length - 1].id);
                  setSelectedFieldId(undefined);
                }}
                onCommand={onCommand}
                existing={existing}
              />
              {issues.length > 0 && (
                <MessageBar intent={issues.some((i) => i.severity === 'error') ? 'error' : 'warning'} layout="multiline">
                  <MessageBarBody>
                    <ul className={s.issues} aria-label="Form issues">
                      {issues.map((i, n) => (
                        <li key={n}>
                          {i.fieldId ? (
                            <button type="button" className={s.issueButton} onClick={() => setSelectedFieldId(i.fieldId)}>
                              {i.message}
                            </button>
                          ) : (
                            i.message
                          )}
                        </li>
                      ))}
                    </ul>
                  </MessageBarBody>
                </MessageBar>
              )}
            </div>

            <div className={mergeClasses(s.pane, s.props)}>
              {selected ? (
                <FieldProperties
                  key={form.id}
                  definition={definition}
                  form={form}
                  field={selected.field}
                  onChange={(next) => editForm((f) => updateField(f, selected.field.id, () => next))}
                  onRename={(id) => {
                    editForm((f) => renameField(f, selected.field.id, id));
                    setSelectedFieldId(id);
                  }}
                  onRemove={() => {
                    editForm((f) => removeField(f, selected.field.id));
                    setSelectedFieldId(undefined);
                  }}
                />
              ) : section ? (
                <SectionProperties
                  form={form}
                  section={section}
                  onChange={(next) => editForm((f) => updateSection(f, section.id, next))}
                  onRemove={() => {
                    editForm((f) => removeSection(f, section.id));
                    setSelectedSectionId(undefined);
                  }}
                />
              ) : (
                <Text>Select a field or section to edit its properties.</Text>
              )}
            </div>

            <div className={mergeClasses(s.pane, s.sticky, s.preview)}>
              <PreviewPane
                definition={definition}
                step={step}
                form={form}
                appLang={lang}
                selectedFieldId={selectedFieldId}
                onSelectField={setSelectedFieldId}
                onSelectStep={setStepId}
              />
            </div>
          </div>
        </>
      )}
    </>
  );
}
