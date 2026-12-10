import { bundledSample } from '@/state/DefinitionContext';
import type { Condition, Field } from '@/generated/serviceDefinition';
import { describeCondition, evaluate, isReadOnly, isRequired, isVisible, validateField, validateForm } from './evaluate';
import { findField } from './model';

const app = bundledSample.forms!.find((f) => f.id === 'renewalApplication')!;
const field = (id: string) => findField(app, id)!.field;

describe('evaluate', () => {
  it('handles compare operators', () => {
    const c = (operator: string, right: unknown, value: unknown) =>
      evaluate({ op: 'compare', left: 'form.x', operator: operator as never, right }, { x: value });
    expect(c('eq', true, true)).toBe(true);
    expect(c('eq', 2, '2')).toBe(true);
    expect(c('ne', 'a', 'b')).toBe(true);
    expect(c('gt', 5, 6)).toBe(true);
    expect(c('le', 5, 6)).toBe(false);
    expect(c('gt', 5, undefined)).toBe(false);
    expect(c('in', ['a', 'b'], 'b')).toBe(true);
    expect(c('notIn', ['a'], 'b')).toBe(true);
    expect(c('contains', 'b', ['a', 'b'])).toBe(true);
    expect(c('startsWith', 'TL', 'TL-1')).toBe(true);
    expect(c('isEmpty', undefined, '')).toBe(true);
    expect(c('isNotEmpty', undefined, [])).toBe(false);
    expect(c('between', [1, 3], 2)).toBe(true);
    expect(c('matches', '^\\d+$', '12')).toBe(true);
  });

  it('handles groups, nested paths, refs and unknown expressions', () => {
    const values = { activity: { riskLevel: 'high' }, a: 1, b: 1 };
    expect(evaluate({ op: 'compare', left: 'form.activity.riskLevel', operator: 'eq', right: 'high' }, values)).toBe(true);
    expect(evaluate({ op: 'compare', left: 'form.a', operator: 'eq', rightRef: 'form.b' }, values)).toBe(true);
    expect(evaluate({ op: 'compare', left: 'user.accountId', operator: 'eq', right: 'x' }, {}, { user: { accountId: 'x' } })).toBe(true);
    const t: Condition = { op: 'always' };
    const f: Condition = { op: 'not', conditions: [t] };
    expect(evaluate({ op: 'and', conditions: [t, f] }, {})).toBe(false);
    expect(evaluate({ op: 'or', conditions: [t, f] }, {})).toBe(true);
    expect(evaluate({ op: 'expr', expression: 'x()' }, {})).toBe(true);
    expect(evaluate({ op: 'expr', expression: 'x()' }, {}, {}, false)).toBe(false);
    expect(evaluate(undefined, {})).toBe(true);
    expect(evaluate({ op: 'compare', left: 'step.review.outcome', operator: 'eq', right: 'x' }, {})).toBe(true);
  });

  it('applies conditional visibility and required from the sample', () => {
    const addr = field('newAddress');
    expect(isVisible(addr, {})).toBe(false);
    expect(isVisible(addr, { premisesChanged: true })).toBe(true);
    expect(isRequired(addr, { premisesChanged: true })).toBe(true);
    expect(isRequired(addr, {})).toBe(false);
    expect(isReadOnly(field('companyName'), {})).toBe(true);
  });

  it('validates required, patterns, ranges and files', () => {
    expect(validateField(field('contactEmail'), undefined, {})?.en).toBe('This field is required');
    expect(validateField(field('contactEmail'), 'nope', {})?.en).toBe('Enter a valid email address');
    expect(validateField(field('contactEmail'), 'a@b.co', {})).toBeUndefined();
    expect(validateField(field('mobile'), '0501234567', {})?.en).toBe('Use the format +9715XXXXXXXX');
    expect(validateField(field('employees'), 0, {})?.en).toBe('At least 1 employee');
    expect(validateField(field('employees'), 6000, {})?.en).toBe('Maximum 5000');
    // Hidden fields are never validated.
    expect(validateField(field('newAddress'), undefined, {})).toBeUndefined();
    expect(validateField(field('newAddress'), undefined, { premisesChanged: true })?.en).toBe('This field is required');

    const tenancy = field('tenancyContract');
    expect(validateField(tenancy, [{ name: 'a.exe', sizeMb: 1 }], {})?.en).toMatch(/Allowed types/);
    expect(validateField(tenancy, [{ name: 'a.pdf', sizeMb: 20 }], {})?.en).toBe('Max 10 MB per file');
    expect(validateField(tenancy, [{ name: 'a.pdf', sizeMb: 1 }, { name: 'b.pdf', sizeMb: 1 }], {})?.en).toBe('Up to 1 file(s)');
    // The server-only expression rule is skipped on the client.
    expect(validateField(tenancy, [{ name: 'a.PDF', sizeMb: 1 }], {})).toBeUndefined();

    const lengthy: Field = { id: 'x', type: 'text', label: { en: 'X' }, validation: [{ type: 'maxLength', value: 3, message: { en: 'too long' } }] };
    expect(validateField(lengthy, 'abcd', {})?.en).toBe('too long');
  });

  it('validates a whole form', () => {
    const errors = validateForm(app, {});
    expect(Object.keys(errors)).toEqual(expect.arrayContaining(['license', 'activity', 'renewalPeriodYears', 'contactEmail', 'mobile', 'tenancyContract']));
    expect(errors).not.toHaveProperty('newAddress');
    expect(errors).not.toHaveProperty('companyName');
  });

  it('describes conditions', () => {
    expect(describeCondition(field('newAddress').visibleWhen)).toBe('premisesChanged = true');
    expect(describeCondition({ op: 'and', conditions: [{ op: 'compare', left: 'form.a', operator: 'isEmpty' }, { op: 'expr', expression: 'x > 1' }] })).toBe('a isEmpty AND x > 1');
  });
});
