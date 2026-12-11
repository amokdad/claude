import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { aiApi, type AiPage } from './aiApi';

export interface AiPanelRequest {
  /** Prefill the prompt box. */
  prompt?: string;
  /** Override the page context (e.g. 'new' right after creating a service). */
  page?: AiPage;
  /** Send the prompt right away, once the open service has this id. */
  autoSendFor?: string;
}

interface AiState {
  /** True when the API has a usable Azure OpenAI connection. AI entry points render only then. */
  enabled: boolean;
  refresh: () => Promise<void>;
  panelOpen: boolean;
  request?: AiPanelRequest;
  openPanel: (req?: AiPanelRequest) => void;
  closePanel: () => void;
  /** Clears a request once the panel has taken it. */
  consumeRequest: () => void;
}

const Ctx = createContext<AiState | null>(null);

export function AiProvider({ children, initialEnabled }: { children: ReactNode; initialEnabled?: boolean }) {
  const [enabled, setEnabled] = useState(initialEnabled ?? false);
  const [panelOpen, setPanelOpen] = useState(false);
  const [request, setRequest] = useState<AiPanelRequest>();

  const refresh = useCallback(async () => {
    try {
      setEnabled((await aiApi.status()).enabled);
    } catch {
      setEnabled(false); // offline or old API: the designer works without AI
    }
  }, []);

  useEffect(() => {
    if (initialEnabled === undefined) void refresh();
  }, [initialEnabled, refresh]);

  const openPanel = useCallback((req?: AiPanelRequest) => {
    setRequest(req);
    setPanelOpen(true);
  }, []);
  const closePanel = useCallback(() => setPanelOpen(false), []);
  const consumeRequest = useCallback(() => setRequest(undefined), []);

  const value = useMemo(
    () => ({ enabled, refresh, panelOpen, request, openPanel, closePanel, consumeRequest }),
    [enabled, refresh, panelOpen, request, openPanel, closePanel, consumeRequest],
  );
  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

/** AI state, or a disabled stub outside <AiProvider> so pages and tests render without it. */
export function useAi(): AiState {
  return (
    useContext(Ctx) ?? {
      enabled: false,
      refresh: async () => undefined,
      panelOpen: false,
      openPanel: () => undefined,
      closePanel: () => undefined,
      consumeRequest: () => undefined,
    }
  );
}
