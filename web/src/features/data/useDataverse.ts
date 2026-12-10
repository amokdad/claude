import { useEffect, useSyncExternalStore } from 'react';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { dataverseApi, type Catalog, type DataverseStatus, type DriftReport, type OrgDirectory } from './dataverseApi';

/**
 * Connection state shared by the Data and Org tabs: selected environment, its imported catalog,
 * org directory and last drift report. This is environment state, not design state, so it lives
 * here rather than in the definition document.
 */
export interface DataverseState {
  status?: DataverseStatus;
  environment?: string;
  catalog?: Catalog;
  org?: OrgDirectory;
  drift?: DriftReport;
  busy: { status?: boolean; sync?: boolean; org?: boolean; drift?: boolean };
  error?: string;
  /** API not reachable: tabs fall back to the design only. */
  offline: boolean;
}

const initial: DataverseState = { busy: {}, offline: false };
let state: DataverseState = initial;
const listeners = new Set<() => void>();

function set(patch: Partial<DataverseState> | ((s: DataverseState) => Partial<DataverseState>)) {
  state = { ...state, ...(typeof patch === 'function' ? patch(state) : patch) };
  listeners.forEach((l) => l());
}
const busy = (key: keyof DataverseState['busy'], value: boolean) => set((s) => ({ busy: { ...s.busy, [key]: value } }));
const message = (e: unknown) => (e instanceof Error ? e.message : String(e));

let started: Promise<void> | undefined;

export const dataverseStore = {
  get: () => state,
  subscribe(l: () => void) {
    listeners.add(l);
    return () => listeners.delete(l);
  },
  /** For tests. */
  reset() {
    started = undefined;
    state = initial;
    listeners.forEach((l) => l());
  },

  /** Loads the environment list once and syncs the default environment. */
  start(): Promise<void> {
    started ??= (async () => {
      busy('status', true);
      try {
        const status = await dataverseApi.status();
        set({ status, offline: false, error: undefined });
        const env = status.defaultEnvironment ?? status.environments[0]?.name;
        if (env) await dataverseStore.select(env);
      } catch {
        set({ offline: true });
      } finally {
        busy('status', false);
      }
    })();
    return started;
  },

  async select(environment: string) {
    set({ environment, catalog: undefined, org: undefined, drift: undefined, error: undefined });
    await Promise.all([dataverseStore.sync(), dataverseStore.loadOrg()]);
  },

  /** Re-imports metadata (read everything) and reloads the catalog. */
  async sync() {
    const env = state.environment;
    if (!env) return;
    busy('sync', true);
    try {
      await dataverseApi.sync(env);
      const catalog = await dataverseApi.catalog(env);
      if (state.environment === env) set({ catalog, error: undefined });
    } catch (e) {
      set({ error: message(e) });
    } finally {
      busy('sync', false);
    }
  },

  async loadOrg() {
    const env = state.environment;
    if (!env) return;
    busy('org', true);
    try {
      const org = await dataverseApi.org(env);
      if (state.environment === env) set({ org });
    } catch (e) {
      set({ error: message(e) });
    } finally {
      busy('org', false);
    }
  },

  async checkDrift(def: ServiceDefinition) {
    const env = state.environment;
    if (!env) return;
    busy('drift', true);
    try {
      const drift = await dataverseApi.drift(env, def);
      if (state.environment === env) set({ drift, error: undefined });
    } catch (e) {
      set({ error: message(e) });
    } finally {
      busy('drift', false);
    }
  },
};

/** Subscribes to the shared Dataverse state and starts loading it on first use. */
export function useDataverse(): DataverseState {
  const s = useSyncExternalStore(dataverseStore.subscribe, dataverseStore.get, dataverseStore.get);
  useEffect(() => {
    void dataverseStore.start();
  }, []);
  return s;
}
