import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { api, type DefinitionIssue, type ServiceSummary } from '@/api/client';
import { blankService, type NewServiceInput } from './newService';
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
  /** Services stored in the API (empty when offline). */
  services: ServiceSummary[];
  /** Opens the latest version of another service. */
  open: (key: string) => Promise<void>;
  /** Creates a blank service in the API and opens it. */
  create: (input: NewServiceInput) => Promise<void>;
  /** Saves the open version to the API. Throws SaveError with validation issues. */
  save: () => Promise<DefinitionIssue[]>;
}

export class SaveError extends Error {
  constructor(
    message: string,
    readonly issues: DefinitionIssue[] = [],
  ) {
    super(message);
  }
}

const Ctx = createContext<DefinitionState | null>(null);

export const bundledSample = sample as unknown as ServiceDefinition;

const LAST_KEY = 'vsd.service';

function remember(key: string) {
  try {
    localStorage.setItem(LAST_KEY, key);
  } catch {
    /* storage unavailable */
  }
}

function lastOpened(): string | null {
  try {
    return localStorage.getItem(LAST_KEY);
  } catch {
    return null;
  }
}

export function DefinitionProvider({ children, initial }: { children: ReactNode; initial?: ServiceDefinition }) {
  const [definition, setDefinition] = useState<ServiceDefinition>(initial ?? bundledSample);
  const [dirty, setDirty] = useState(false);
  const [source, setSource] = useState<'api' | 'bundled-sample'>('bundled-sample');
  const [lang, setLang] = useState<Lang>('en');
  const [services, setServices] = useState<ServiceSummary[]>([]);

  const refresh = useCallback(async () => {
    const list = await api.listServices();
    setServices(list);
    return list;
  }, []);

  useEffect(() => {
    if (initial) return;
    let cancelled = false;
    (async () => {
      try {
        const list = await refresh();
        if (cancelled) return;
        const last = lastOpened();
        const key = list.find((s) => s.key === last)?.key ?? list[0]?.key;
        if (!key) {
          // Connected but nothing stored yet: start from a blank, unsaved service.
          setDefinition(blankService({ id: 'newService', code: 'NEW', nameEn: 'New service', nameAr: 'خدمة جديدة' }));
          setSource('api');
          return;
        }
        const d = await api.getService(key);
        if (!cancelled) {
          setDefinition(d);
          setSource('api');
          setDirty(false);
        }
      } catch {
        /* API not running: keep the bundled sample so the designer still works offline. */
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [initial, refresh]);

  const update = useCallback((fn: (d: ServiceDefinition) => ServiceDefinition) => {
    setDefinition((d) => fn(d));
    setDirty(true);
  }, []);
  const replace = useCallback((d: ServiceDefinition) => {
    setDefinition(d);
    setDirty(false);
  }, []);

  const open = useCallback(async (key: string) => {
    const d = await api.getService(key);
    setDefinition(d);
    setDirty(false);
    setSource('api');
    remember(key);
  }, []);

  const saveDefinition = useCallback(
    async (d: ServiceDefinition) => {
      const r = await api.trySaveVersion(d);
      if (!r.ok) {
        const errors = (r.issues ?? []).filter((i) => i.severity === 'Error' || i.severity === 0);
        const detail = errors.length ? errors.map((i) => `${i.path}: ${i.message}`).join('; ') : r.error;
        throw new SaveError(detail || `Save failed (${r.status})`, r.issues ?? []);
      }
      remember(d.metadata.id);
      await refresh().catch(() => undefined);
      return r.issues ?? [];
    },
    [refresh],
  );

  const save = useCallback(async () => {
    const issues = await saveDefinition(definition);
    setDirty(false);
    setSource('api');
    return issues;
  }, [definition, saveDefinition]);

  const create = useCallback(
    async (input: NewServiceInput) => {
      if (services.some((s) => s.key === input.id)) throw new SaveError(`A service with id '${input.id}' already exists.`);
      const d = blankService(input);
      await saveDefinition(d);
      setDefinition(d);
      setDirty(false);
      setSource('api');
    },
    [services, saveDefinition],
  );

  const value = useMemo(
    () => ({ definition, update, replace, dirty, source, lang, setLang, services, open, create, save }),
    [definition, update, replace, dirty, source, lang, services, open, create, save],
  );
  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

export function useDefinition(): DefinitionState {
  const v = useContext(Ctx);
  if (!v) throw new Error('useDefinition must be used inside <DefinitionProvider>');
  return v;
}
