import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { api } from '@/api/client';
import type { Lang } from '@/shared/i18n';
import sample from '@samples/trade-license-renewal.json';

/**
 * Shared editor state. Every tab reads and edits the same ServiceDefinition document;
 * tabs never keep their own copy. Use `update` with an immutable updater.
 */
interface DefinitionState {
  definition: ServiceDefinition;
  update: (fn: (d: ServiceDefinition) => ServiceDefinition) => void;
  replace: (d: ServiceDefinition) => void;
  dirty: boolean;
  source: 'api' | 'bundled-sample';
  lang: Lang;
  setLang: (l: Lang) => void;
}

const Ctx = createContext<DefinitionState | null>(null);

export const bundledSample = sample as unknown as ServiceDefinition;

export function DefinitionProvider({ children, initial }: { children: ReactNode; initial?: ServiceDefinition }) {
  const [definition, setDefinition] = useState<ServiceDefinition>(initial ?? bundledSample);
  const [dirty, setDirty] = useState(false);
  const [source, setSource] = useState<'api' | 'bundled-sample'>('bundled-sample');
  const [lang, setLang] = useState<Lang>('en');

  useEffect(() => {
    if (initial) return;
    let cancelled = false;
    api
      .getService(bundledSample.metadata.id)
      .then((d) => {
        if (!cancelled) {
          setDefinition(d);
          setSource('api');
        }
      })
      .catch(() => {
        /* API not running: keep the bundled sample so the designer still works offline. */
      });
    return () => {
      cancelled = true;
    };
  }, [initial]);

  const update = useCallback((fn: (d: ServiceDefinition) => ServiceDefinition) => {
    setDefinition((d) => fn(d));
    setDirty(true);
  }, []);
  const replace = useCallback((d: ServiceDefinition) => {
    setDefinition(d);
    setDirty(false);
  }, []);

  const value = useMemo(
    () => ({ definition, update, replace, dirty, source, lang, setLang }),
    [definition, update, replace, dirty, source, lang],
  );
  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

export function useDefinition(): DefinitionState {
  const v = useContext(Ctx);
  if (!v) throw new Error('useDefinition must be used inside <DefinitionProvider>');
  return v;
}
