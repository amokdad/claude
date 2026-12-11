import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { useDefinition } from '@/state/DefinitionContext';
import { evaluate, WIZARD, type StepResult } from './steps';

/**
 * Wizard state: per-stage completeness (recomputed from the definition on every edit),
 * the "guided" sidebar mode, and acknowledgements for things the document cannot prove
 * (e.g. "I ran the rejection path"). Acks are kept per service version in the browser.
 */
interface GuideState {
  results: StepResult[];
  /** First stage with required items left, or undefined when everything required is done. */
  nextUp?: StepResult;
  percent: number;
  guided: boolean;
  setGuided: (v: boolean) => void;
  acks: ReadonlySet<string>;
  toggleAck: (key: string) => void;
}

const MODE_KEY = 'vsd.guide.mode';
const ackKey = (id: string, version: string) => `vsd.guide.ack.${id}@${version}`;

function read(key: string): string | null {
  try {
    return localStorage.getItem(key);
  } catch {
    return null;
  }
}
function write(key: string, value: string) {
  try {
    localStorage.setItem(key, value);
  } catch {
    /* storage unavailable */
  }
}

const Ctx = createContext<GuideState | null>(null);

export function GuideProvider({ children }: { children: ReactNode }) {
  const { definition, dirty, source } = useDefinition();
  const [guided, setGuidedState] = useState(() => read(MODE_KEY) !== 'expert');
  const key = ackKey(definition.metadata.id, definition.versioning.version);
  const [acks, setAcks] = useState<Set<string>>(() => new Set(JSON.parse(read(key) ?? '[]') as string[]));

  useEffect(() => {
    setAcks(new Set(JSON.parse(read(key) ?? '[]') as string[]));
  }, [key]);

  const setGuided = useCallback((v: boolean) => {
    setGuidedState(v);
    write(MODE_KEY, v ? 'guided' : 'expert');
  }, []);

  const toggleAck = useCallback(
    (k: string) =>
      setAcks((prev) => {
        const next = new Set(prev);
        if (next.has(k)) next.delete(k);
        else next.add(k);
        write(key, JSON.stringify([...next]));
        return next;
      }),
    [key],
  );

  const value = useMemo(() => {
    const ctx = { saved: source === 'api' && !dirty };
    const results = WIZARD.map((s, i) => evaluate(s, i, definition, ctx, acks));
    const total = results.reduce((a, r) => a + r.total, 0);
    const done = results.reduce((a, r) => a + r.done, 0);
    return {
      results,
      nextUp: results.find((r) => r.requiredLeft > 0),
      percent: total ? Math.round((done / total) * 100) : 0,
      guided,
      setGuided,
      acks,
      toggleAck,
    };
  }, [definition, dirty, source, acks, guided, setGuided, toggleAck]);

  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

export function useGuide(): GuideState {
  const v = useContext(Ctx);
  if (!v) throw new Error('useGuide must be used inside <GuideProvider>');
  return v;
}

/** Same as useGuide, but undefined outside the provider (pages rendered alone in tests). */
export const useOptionalGuide = () => useContext(Ctx) ?? undefined;
