import { bundledSample } from '@/state/DefinitionContext';
import type { Form, ServiceDefinition } from '@/generated/serviceDefinition';
import {
  addSection,
  allFields,
  checkForm,
  createFormForStep,
  findField,
  formForStep,
  formSteps,
  insertField,
  moveField,
  moveSection,
  newField,
  ownedColumnName,
  removeField,
  renameField,
  setBindingMode,
  uniqueId,
} from './model';
import { dragToCommand } from './FormCanvas';

const def = bundledSample;
const app = def.forms!.find((f) => f.id === 'renewalApplication')!;
const ids = (f: Form, sectionId: string) => f.sections.find((s) => s.id === sectionId)!.fields.map((x) => x.id);

describe('forms model', () => {
  it('lists interactive steps and resolves their forms', () => {
    const steps = formSteps(def).map((s) => s.id);
    expect(steps).toEqual(expect.arrayContaining(['submit', 'review', 'info', 'inspection', 'approve', 'pay']));
    expect(steps).not.toContain('noc');
    expect(formForStep(def, def.journey.steps.find((s) => s.id === 'review'))?.id).toBe('reviewForm');
  });

  it('creates a form for a step without one and links it', () => {
    const next = createFormForStep(def, 'pay');
    const pay = next.journey.steps.find((s) => s.id === 'pay')!;
    const form = formForStep(next, pay)!;
    expect(form.channel).toBe('portal');
    expect(form.table).toBe('vsd_licenserenewal');
    expect(next.forms).toHaveLength(def.forms!.length + 1);
    expect(createFormForStep(next, 'pay')).toBe(next);
  });

  it('creates owned fields with a prefixed column and unique ids', () => {
    const f1 = newField(def, app, 'text');
    expect(f1.binding).toEqual({ mode: 'owned', table: 'vsd_licenserenewal', column: 'vsd_newtext' });
    const withF1 = insertField(app, 'license', 0, f1);
    expect(newField(def, withF1, 'text').id).toBe('newText2');
    expect(newField(def, app, 'choice').options).toHaveLength(2);
    expect(newField(def, app, 'file').file?.accept).toContain('.pdf');
    expect(newField(def, app, 'readOnlyInfo').binding).toBeUndefined();
    expect(uniqueId('a', ['a', 'a2'])).toBe('a3');
    expect(ownedColumnName(def, 'Tenancy_Contract')).toBe('vsd_tenancycontract');
  });

  it('moves fields within and across sections', () => {
    expect(ids(moveField(app, 'license', 'license', 2), 'license')).toEqual(['companyName', 'activity', 'license']);
    const moved = moveField(app, 'mobile', 'license', 0);
    expect(ids(moved, 'license')[0]).toBe('mobile');
    expect(ids(moved, 'renewal')).not.toContain('mobile');
    expect(allFields(moved)).toHaveLength(allFields(app).length);
  });

  it('moves, adds and removes sections and fields', () => {
    expect(moveSection(app, 0, 2).sections.map((s) => s.id)).toEqual(['renewal', 'documents', 'license']);
    const added = addSection(app);
    expect(added.sections.at(-1)).toMatchObject({ id: 'section', fields: [] });
    expect(findField(removeField(app, 'mobile'), 'mobile')).toBeUndefined();
  });

  it('renames a field and rewrites form.<id> references', () => {
    const renamed = renameField(app, 'premisesChanged', 'moved');
    const addr = findField(renamed, 'newAddress')!.field;
    expect(addr.visibleWhen?.left).toBe('form.moved');
    expect(addr.requiredWhen?.left).toBe('form.moved');
    expect(renameField(app, 'premisesChanged', 'mobile')).toBe(app);
  });

  it('switches binding modes', () => {
    const field = findField(app, 'employees')!.field;
    expect(setBindingMode(def, app, field, 'bound').binding).toMatchObject({ mode: 'bound', column: 'vsd_employees' });
    expect(setBindingMode(def, app, field, 'unbound').binding).toEqual({ mode: 'unbound' });
    const bare = { ...field, binding: undefined };
    expect(setBindingMode(def, app, bare, 'owned').binding).toMatchObject({ mode: 'owned', column: 'vsd_employees' });
  });

  it('reports design issues', () => {
    expect(checkForm(def, app).filter((i) => i.severity === 'error')).toEqual([]);
    const broken: Form = {
      ...app,
      sections: [
        {
          id: 's',
          label: { en: 'S' },
          fields: [
            { id: 'a', type: 'choice', label: { en: 'A' }, binding: { mode: 'owned' } },
            { id: 'a', type: 'text', label: { en: '', ar: 'ب' }, visibleWhen: { op: 'compare', left: 'form.ghost', operator: 'eq', right: 1 } },
            { id: 'p', type: 'text', label: { en: 'P', ar: 'ب' }, validation: [{ type: 'pattern', value: '([', message: { en: 'x' } }] },
          ],
        },
      ],
    };
    const messages = checkForm(def as ServiceDefinition, broken).map((i) => i.message);
    expect(messages).toEqual(
      expect.arrayContaining([
        'Duplicate field id "a"',
        'Field "a" has no English label',
        'Choice "A" has no options',
        'Field "A" is owned but has no column',
        'Invalid pattern on "P"',
        'Section "S" has no Arabic label',
        'A condition refers to form.ghost, which is not on this form',
      ]),
    );
  });
});

describe('dragToCommand', () => {
  it('drops a palette item on a field or an empty section', () => {
    expect(dragToCommand(app, 'palette:email', 'field:activity')).toEqual({ kind: 'addField', type: 'email', sectionId: 'license', index: 2 });
    expect(dragToCommand(app, 'palette:file', 'drop:documents')).toEqual({ kind: 'addField', type: 'file', sectionId: 'documents', index: 2 });
  });

  it('moves fields and sections', () => {
    expect(dragToCommand(app, 'field:mobile', 'field:license')).toEqual({ kind: 'moveField', fieldId: 'mobile', sectionId: 'license', index: 0 });
    expect(dragToCommand(app, 'section:documents', 'section:license')).toEqual({ kind: 'moveSection', from: 2, to: 0 });
    expect(dragToCommand(app, 'section:documents', 'field:license')).toEqual({ kind: 'moveSection', from: 2, to: 0 });
    expect(dragToCommand(app, 'field:mobile', undefined)).toBeUndefined();
    expect(dragToCommand(app, 'field:mobile', 'field:mobile')).toBeUndefined();
  });
});
