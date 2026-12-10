import { formatMessage, TEMPLATES } from './messages';
import fixture from './__fixtures__/sample-run.json';
import type { SimulationResult } from './types';

describe('reason messages', () => {
  it('formats in English and Arabic with args', () => {
    const m = { code: 'assign.roundRobin', args: { team: 'Reviewers – North', user: 'Omar Saleh' }, text: 'x' };
    expect(formatMessage(m, 'en')).toBe('Round-robin in Reviewers – North: next in rotation is Omar Saleh.');
    expect(formatMessage(m, 'ar')).toContain('Omar Saleh');
    expect(formatMessage({ code: 'unknown.code', args: {}, text: 'Server text' }, 'ar')).toBe('Server text');
  });

  it('has an en/ar template for every code in a real run, matching the server English', () => {
    const run = fixture as unknown as SimulationResult;
    for (const m of run.trace.flatMap((e) => e.reasons)) {
      expect(TEMPLATES[m.code], m.code).toBeDefined();
      expect(formatMessage(m, 'en')).toBe(m.text);
      expect(TEMPLATES[m.code].ar.length).toBeGreaterThan(0);
    }
  });
});
