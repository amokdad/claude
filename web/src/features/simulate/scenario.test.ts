import { bundledSample } from '@/state/DefinitionContext';
import {
  buildData,
  buildInput,
  defaultStart,
  deriveOutcomeChoices,
  deriveSampleFields,
  expressionPaths,
  FALLBACK,
  humanSteps,
} from './scenario';

describe('expressionPaths', () => {
  it('finds paths but not functions, keywords, strings or durations', () => {
    expect(expressionPaths("sum(fees.amount) > 3000 && today() + P6M < form.x.date || var.y == 'a.b' and not true")).toEqual([
      'fees.amount',
      'form.x.date',
      'var.y',
    ]);
  });
});

describe('deriveSampleFields on the sample', () => {
  const fields = deriveSampleFields(bundledSample);
  const byPath = Object.fromEntries(fields.map((f) => [f.path, f]));

  it('collects every input the rules read, expanding variables', () => {
    expect(Object.keys(byPath)).toEqual(
      expect.arrayContaining([
        'form.license.status',
        'form.license.daysToExpiry',
        'form.activity.riskLevel',
        'form.premisesChanged',
        'form.renewalPeriodYears',
        'applicant.account.region',
      ]),
    );
    expect(Object.keys(byPath).some((p) => p.startsWith('var.') || p.startsWith('fees') || p.startsWith('case.'))).toBe(false);
  });

  it('types inputs from form fields and rule literals', () => {
    expect(byPath['form.premisesChanged'].kind).toBe('boolean');
    expect(byPath['form.renewalPeriodYears'].kind).toBe('choice');
    expect(byPath['form.renewalPeriodYears'].options.map((o) => o.value)).toEqual([1, 2, 3]);
    expect(byPath['form.license.daysToExpiry'].kind).toBe('number');
    expect(byPath['applicant.account.region'].options.map((o) => o.value)).toEqual(expect.arrayContaining(['North', 'South']));
    expect(byPath['form.license.status'].options.map((o) => o.value)).toEqual(['active', 'expired']);
    expect(byPath['form.activity.riskLevel'].options.map((o) => o.value)).toContain('high');
    expect(byPath['applicant.account.region'].usedBy).toEqual(expect.arrayContaining(['t6', 'asgReviewByRegion']));
  });
});

describe('deriveOutcomeChoices', () => {
  const choices = deriveOutcomeChoices(bundledSample);
  it('offers steps with several outcomes and automated fallbacks', () => {
    const ids = choices.map((c) => c.stepId);
    expect(ids).toEqual(expect.arrayContaining(['review', 'inspection', 'noc', 'approve', 'pay']));
    expect(ids).not.toContain('submit');
    expect(choices.find((c) => c.stepId === 'noc')!.options.map((o) => o.id)).toContain(FALLBACK);
    expect(choices.find((c) => c.stepId === 'review')!.defaultId).toBe('recommend');
    expect(choices.find((c) => c.stepId === 'pay')!.defaultId).toBe('paid');
  });
  it('lists human steps for durations', () => {
    expect(humanSteps(bundledSample).map((s) => s.id)).toEqual(['review', 'info', 'inspection', 'approve', 'pay']);
  });
});

describe('buildInput', () => {
  it('nests data, drops empty visits and durations', () => {
    expect(buildData({ 'form.a.b': 1, 'form.c': true, 'x.y': '' })).toEqual({ form: { a: { b: 1 }, c: true } });
    const input = buildInput({
      values: { 'applicant.account.region': 'North' },
      applicantName: 'Mariam',
      outcomes: { review: ['returnForInfo', ''], pay: [''] },
      startAt: '2026-12-07T09:00',
      defaultStepDuration: 'P1D',
      durations: { review: 'P2D', pay: ' ' },
      outOfOffice: ['uOmar'],
      workload: { uHuda: 3, uTariq: 0 },
    });
    expect(input.data).toEqual({ applicant: { account: { region: 'North' }, name: 'Mariam' } });
    expect(input.outcomes).toEqual({ review: ['returnForInfo'] });
    expect(input.durations).toEqual({ review: 'P2D' });
    expect(input.workload).toEqual({ uHuda: 3 });
    expect(input.startAt).toMatch(/^2026-12-0[67]T/);
  });
  it('defaults the start to next Monday 09:00', () => {
    expect(defaultStart(new Date(2026, 11, 10))).toBe('2026-12-14T09:00'); // Thursday → Monday
    expect(defaultStart(new Date(2026, 11, 7))).toBe('2026-12-14T09:00');  // Monday → next Monday
  });
});
