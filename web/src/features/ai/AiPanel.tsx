import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useLocation, useNavigate } from 'react-router';
import {
  Accordion,
  AccordionHeader,
  AccordionItem,
  AccordionPanel,
  Badge,
  Button,
  DrawerBody,
  DrawerHeader,
  DrawerHeaderTitle,
  makeStyles,
  shorthands,
  MessageBar,
  MessageBarBody,
  MessageBarTitle,
  OverlayDrawer,
  Spinner,
  Text,
  Textarea,
  tokens,
} from '@fluentui/react-components';
import { ArrowResetRegular, CheckmarkRegular, DismissRegular, SendRegular, SparkleRegular, StopRegular } from '@fluentui/react-icons';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { useDefinition } from '@/state/DefinitionContext';
import { aiApi, AiError, type AiPage, type AiTurn, type AssistResult } from './aiApi';
import { useAi } from './AiContext';
import { readablePath, summarizeDiff } from './diff';
import { PAGE_LABEL, S, SUGGESTIONS, tr } from './strings';

const useStyles = makeStyles({
  // Sits below the app header so the header (language, theme, Ask AI) stays usable while the panel is open.
  drawer: { insetBlockStart: '56px', height: 'calc(100% - 56px)', boxShadow: tokens.shadow16 },
  body: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalM, paddingBlockEnd: tokens.spacingVerticalL },
  intro: { color: tokens.colorNeutralForeground3 },
  chips: { display: 'flex', flexWrap: 'wrap', gap: tokens.spacingHorizontalXS },
  chip: { fontWeight: tokens.fontWeightRegular, textAlign: 'start', height: 'auto', paddingBlock: tokens.spacingVerticalXS },
  log: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS },
  turn: {
    display: 'flex',
    flexDirection: 'column',
    gap: '2px',
    paddingBlock: tokens.spacingVerticalXS,
    paddingInline: tokens.spacingHorizontalM,
    borderRadius: tokens.borderRadiusLarge,
  },
  userTurn: { background: tokens.colorBrandBackground2, alignSelf: 'flex-end', maxWidth: '90%' },
  aiTurn: { background: tokens.colorNeutralBackground3, alignSelf: 'flex-start', maxWidth: '90%' },
  who: { color: tokens.colorNeutralForeground3 },
  composer: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS },
  row: { display: 'flex', gap: tokens.spacingHorizontalS, alignItems: 'center', flexWrap: 'wrap' },
  grow: { flex: 1 },
  card: {
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalS,
    padding: tokens.spacingHorizontalM,
    borderRadius: tokens.borderRadiusLarge,
    ...shorthands.border('1px', 'solid', tokens.colorNeutralStroke2),
    background: tokens.colorNeutralBackground1,
  },
  group: { display: 'flex', flexDirection: 'column', gap: '2px' },
  item: { display: 'flex', gap: tokens.spacingHorizontalS, alignItems: 'center' },
  code: {
    fontFamily: tokens.fontFamilyMonospace,
    fontSize: tokens.fontSizeBase100,
    whiteSpace: 'pre-wrap',
    wordBreak: 'break-word',
    margin: 0,
  },
  op: {
    display: 'flex',
    flexDirection: 'column',
    gap: '2px',
    paddingBlock: tokens.spacingVerticalXS,
    borderBlockEndWidth: '1px',
    borderBlockEndStyle: 'solid',
    borderBlockEndColor: tokens.colorNeutralStroke3,
  },
});

const DESIGN_PAGES: AiPage[] = ['journey', 'forms', 'rules', 'org', 'data', 'simulate', 'versions', 'deploy'];

function pageFromPath(pathname: string): AiPage | undefined {
  const seg = pathname.split('/').filter(Boolean)[0] as AiPage | undefined;
  return seg && DESIGN_PAGES.includes(seg) ? seg : undefined;
}

const short = (v: unknown) => {
  if (v === undefined || v === null) return '';
  const text = JSON.stringify(v, null, 1);
  return text.length > 600 ? `${text.slice(0, 600)}…` : text;
};

/** The AI side panel: prompt, conversation, and a preview of proposed changes to apply or discard. */
export function AiPanel() {
  const s = useStyles();
  const { definition, update, lang } = useDefinition();
  const { panelOpen, closePanel, request, consumeRequest, enabled } = useAi();
  const location = useLocation();
  const navigate = useNavigate();
  const [prompt, setPrompt] = useState('');
  const [pageOverride, setPageOverride] = useState<AiPage>();
  const [history, setHistory] = useState<AiTurn[]>([]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [notice, setNotice] = useState<string>();
  const [proposal, setProposal] = useState<{ result: AssistResult; base: ServiceDefinition }>();
  const abort = useRef<AbortController | null>(null);
  const [pendingAuto, setPendingAuto] = useState<{ prompt: string; forId: string; page?: AiPage }>();

  const page = pageOverride ?? pageFromPath(location.pathname);
  const ar = lang === 'ar';

  const send = useCallback(
    async (text: string) => {
      const q = text.trim();
      if (!q || busy) return;
      setBusy(true);
      setError(undefined);
      setNotice(undefined);
      setProposal(undefined);
      const base = definition;
      const ctrl = new AbortController();
      abort.current = ctrl;
      const turns = [...history, { role: 'user' as const, content: q }];
      setHistory(turns);
      setPrompt('');
      try {
        const result = await aiApi.assist({ definition: base, page, prompt: q, history }, ctrl.signal);
        setHistory([...turns, { role: 'assistant', content: result.summary }]);
        if (result.definition) setProposal({ result, base });
        else if (result.issues.length) setProposal({ result, base });
      } catch (e) {
        if (ctrl.signal.aborted) return;
        setError(e instanceof AiError || e instanceof Error ? e.message : String(e));
      } finally {
        abort.current = null;
        setBusy(false);
      }
    },
    [busy, definition, history, page],
  );

  // Requests from elsewhere (e.g. the New service dialog).
  useEffect(() => {
    if (!panelOpen || !request) return;
    setPageOverride(request.page);
    if (request.page === 'new') {
      setHistory([]);
      setProposal(undefined);
    }
    if (request.autoSendFor && request.prompt) setPendingAuto({ prompt: request.prompt, forId: request.autoSendFor, page: request.page });
    else if (request.prompt) setPrompt(request.prompt);
    consumeRequest();
  }, [panelOpen, request, consumeRequest]);

  // Auto-send once the service it was meant for is open and the page context has switched.
  useEffect(() => {
    if (pendingAuto && definition.metadata.id === pendingAuto.forId && page === pendingAuto.page && !busy) {
      setPendingAuto(undefined);
      void send(pendingAuto.prompt);
    }
  }, [pendingAuto, definition, page, busy, send]);

  // Leaving "new" mode once the user navigates.
  useEffect(() => {
    if (pageOverride === 'new' && !busy && !proposal && history.length > 0) setPageOverride(undefined);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [location.pathname]);

  const groups = useMemo(() => (proposal?.result.definition ? summarizeDiff(proposal.base, proposal.result.definition) : []), [proposal]);
  const stale = proposal !== undefined && proposal.base !== definition;
  const errors = proposal?.result.issues.filter((i) => i.severity === 'error') ?? [];
  const warnings = proposal?.result.issues.filter((i) => i.severity === 'warning') ?? [];

  const apply = () => {
    const next = proposal?.result.definition;
    if (!next || stale) return;
    update(() => next);
    setProposal(undefined);
    setNotice(tr(S.applied, lang));
    if (pageOverride === 'new') {
      setPageOverride(undefined);
      // The guided overview shows what the draft covers and what is still missing.
      navigate('/guide');
    }
  };

  const discard = () => {
    setProposal(undefined);
    setNotice(tr(S.discarded, lang));
  };

  const reset = () => {
    abort.current?.abort();
    setHistory([]);
    setProposal(undefined);
    setError(undefined);
    setNotice(undefined);
    setPageOverride(undefined);
  };

  const kindBadge = (kind: 'added' | 'removed' | 'changed') => (
    <Badge appearance="tint" size="small" color={kind === 'added' ? 'success' : kind === 'removed' ? 'danger' : 'informative'}>
      {tr(S[kind], lang)}
    </Badge>
  );

  return (
    <OverlayDrawer className={s.drawer} open={panelOpen} onOpenChange={(_, d) => !d.open && closePanel()} position="end" size="medium" modalType="non-modal">
      <DrawerHeader>
        <DrawerHeaderTitle
          action={
            <div className={s.row}>
              <Button
                appearance="subtle"
                icon={<ArrowResetRegular />}
                onClick={reset}
                aria-label={tr(S.clear, lang)}
                title={tr(S.clear, lang)}
              />
              <Button appearance="subtle" icon={<DismissRegular />} onClick={closePanel} aria-label={tr(S.close, lang)} />
            </div>
          }
        >
          <span className={s.row}>
            <SparkleRegular />
            {tr(S.title, lang)}
            {page && <Badge appearance="outline">{tr(PAGE_LABEL[page], lang)}</Badge>}
          </span>
        </DrawerHeaderTitle>
      </DrawerHeader>
      <DrawerBody className={s.body}>
        {!enabled && (
          <MessageBar intent="warning">
            <MessageBarBody>{tr(S.notConfigured, lang)}</MessageBarBody>
          </MessageBar>
        )}
        {history.length === 0 && (
          <>
            <Text className={s.intro}>{tr(S.intro, lang)}</Text>
            {page && SUGGESTIONS[page] && (
              <div className={s.chips}>
                {SUGGESTIONS[page]!.map((x) => (
                  <Button
                    key={x.en}
                    size="small"
                    appearance="outline"
                    className={s.chip}
                    icon={<SparkleRegular />}
                    onClick={() => setPrompt(tr(x, lang))}
                  >
                    {tr(x, lang)}
                  </Button>
                ))}
              </div>
            )}
          </>
        )}

        {history.length > 0 && (
          <div className={s.log} aria-live="polite">
            {history.map((h, i) => (
              <div key={i} className={`${s.turn} ${h.role === 'user' ? s.userTurn : s.aiTurn}`}>
                <Text size={100} weight="semibold" className={s.who}>
                  {h.role === 'user' ? tr(S.you, lang) : tr(S.ai, lang)}
                </Text>
                <Text dir="auto">{h.content}</Text>
              </div>
            ))}
          </div>
        )}

        {busy && <Spinner size="small" label={tr(S.thinking, lang)} labelPosition="after" />}
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {notice && !proposal && (
          <MessageBar intent="success">
            <MessageBarBody>{notice}</MessageBarBody>
          </MessageBar>
        )}

        {proposal && (
          <section className={s.card} aria-label={tr(S.apply, lang)}>
            {groups.length === 0 && errors.length === 0 && <Text>{tr(S.noChanges, lang)}</Text>}
            {groups.map((g) => (
              <div key={g.id} className={s.group}>
                <Text weight="semibold">{tr(g.label, lang)}</Text>
                {g.items.map((it) => (
                  <div key={it.key} className={s.item}>
                    {kindBadge(it.kind)}
                    <Text>{(ar ? it.label?.ar || it.label?.en : it.label?.en) || it.key}</Text>
                    {it.label && (
                      <Text size={200} className={s.who}>
                        {it.key}
                      </Text>
                    )}
                  </div>
                ))}
              </div>
            ))}

            {errors.length > 0 && (
              <MessageBar intent={proposal.result.canApply ? 'warning' : 'error'} layout="multiline">
                <MessageBarBody>
                  {!proposal.result.canApply && <MessageBarTitle>{tr(S.cannotApply, lang)}</MessageBarTitle>}
                  {errors.slice(0, 6).map((i, n) => (
                    <div key={n}>
                      {i.path && <code>{i.path}</code>} {i.message}
                    </div>
                  ))}
                </MessageBarBody>
              </MessageBar>
            )}
            {warnings.length > 0 && (
              <MessageBar intent="info" layout="multiline">
                <MessageBarBody>
                  <MessageBarTitle>{tr(S.warnings, lang)}</MessageBarTitle>
                  {warnings.slice(0, 6).map((i, n) => (
                    <div key={n}>{i.message}</div>
                  ))}
                </MessageBarBody>
              </MessageBar>
            )}
            {stale && (
              <MessageBar intent="warning">
                <MessageBarBody>{tr(S.stale, lang)}</MessageBarBody>
              </MessageBar>
            )}

            {proposal.result.changes.length > 0 && (
              <Accordion collapsible>
                <AccordionItem value="ops">
                  <AccordionHeader size="small">{tr(S.details, lang)}</AccordionHeader>
                  <AccordionPanel>
                    {proposal.result.changes.map((c, i) => (
                      <div key={i} className={s.op}>
                        <Text size={200} weight="semibold">
                          {c.op} · {readablePath(c.path)}
                        </Text>
                        {c.before !== undefined && c.before !== null && <pre className={s.code}>− {short(c.before)}</pre>}
                        {c.after !== undefined && c.after !== null && <pre className={s.code}>+ {short(c.after)}</pre>}
                      </div>
                    ))}
                  </AccordionPanel>
                </AccordionItem>
              </Accordion>
            )}

            <div className={s.row}>
              <Button appearance="primary" icon={<CheckmarkRegular />} onClick={apply} disabled={!proposal.result.canApply || stale}>
                {tr(S.apply, lang)}
              </Button>
              <Button icon={<DismissRegular />} onClick={discard}>
                {tr(S.discard, lang)}
              </Button>
            </div>
          </section>
        )}

        <div className={s.composer}>
          <Textarea
            value={prompt}
            onChange={(_, d) => setPrompt(d.value)}
            placeholder={tr(S.placeholder, lang)}
            resize="vertical"
            rows={3}
            disabled={!enabled}
            aria-label={tr(S.title, lang)}
            onKeyDown={(e) => {
              if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) {
                e.preventDefault();
                void send(prompt);
              }
            }}
          />
          <div className={s.row}>
            <Text size={200} className={`${s.grow} ${s.who}`}>
              Ctrl + Enter
            </Text>
            {busy ? (
              <Button icon={<StopRegular />} onClick={() => abort.current?.abort()}>
                {tr(S.stop, lang)}
              </Button>
            ) : (
              <Button appearance="primary" icon={<SendRegular />} onClick={() => void send(prompt)} disabled={!enabled || !prompt.trim()}>
                {tr(S.send, lang)}
              </Button>
            )}
          </div>
        </div>
      </DrawerBody>
    </OverlayDrawer>
  );
}
