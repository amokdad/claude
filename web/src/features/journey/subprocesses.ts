import type { Journey, LocalizedText, ServiceDefinition, Step, SubProcess } from '@/generated/serviceDefinition';
import { LANE_HEIGHT, laneIndex, uniqueId } from './model';
import { idFromLabel } from './statuses';

/**
 * Embedded sub-processes (def.subProcesses): reusable journeys that subProcess steps call.
 * The Journey page edits one by "scoping" the definition: the sub-process journey is swapped
 * in as def.journey, so every journey editor and model function works on it unchanged.
 */

/** A minimal runnable journey: start -> end. */
export function emptyJourney(): Journey {
  const y = (ch: Step['channel']) => laneIndex({ startStepId: '', steps: [], transitions: [] }, ch) * LANE_HEIGHT + 68;
  return {
    startStepId: 'start',
    steps: [
      { id: 'start', type: 'start', name: { en: 'Start', ar: 'البداية' }, channel: 'system', position: { x: 40, y: y('system') } },
      { id: 'end', type: 'end', name: { en: 'End', ar: 'النهاية' }, channel: 'system', position: { x: 480, y: y('system') }, end: { result: 'success' } },
    ],
    transitions: [{ id: 'start_end', from: 'start', to: 'end' }],
  };
}

export function addSubProcess(def: ServiceDefinition, name: LocalizedText = { en: 'New sub-process', ar: 'عملية فرعية جديدة' }): { definition: ServiceDefinition; id: string } {
  const list = def.subProcesses ?? [];
  const id = uniqueId(idFromLabel(name.en) || 'subProcess', list.map((x) => x.id));
  return { definition: { ...def, subProcesses: [...list, { id, name, journey: emptyJourney() }] }, id };
}

export function updateSubProcess(def: ServiceDefinition, id: string, patch: Partial<Omit<SubProcess, 'id'>>): ServiceDefinition {
  return { ...def, subProcesses: (def.subProcesses ?? []).map((x) => (x.id === id ? { ...x, ...patch } : x)) };
}

/** Every journey in the definition: the main one and each sub-process. */
function mapJourneys(def: ServiceDefinition, fn: (j: Journey) => Journey): ServiceDefinition {
  return {
    ...def,
    journey: fn(def.journey),
    ...(def.subProcesses ? { subProcesses: def.subProcesses.map((p) => ({ ...p, journey: fn(p.journey) })) } : {}),
  };
}

function rewriteCalls(def: ServiceDefinition, from: string, to: string | undefined): ServiceDefinition {
  return mapJourneys(def, (j) =>
    j.steps.some((s) => s.subProcess?.subProcessId === from)
      ? {
          ...j,
          steps: j.steps.map((s) => {
            if (s.subProcess?.subProcessId !== from) return s;
            const call = { ...s.subProcess, subProcessId: to };
            if (!to) delete call.subProcessId;
            return { ...s, subProcess: call };
          }),
        }
      : j,
  );
}

export function renameSubProcessId(def: ServiceDefinition, from: string, to: string): ServiceDefinition {
  const list = def.subProcesses ?? [];
  if (from === to || !/^[a-zA-Z][a-zA-Z0-9_-]*$/.test(to) || list.some((x) => x.id === to)) return def;
  return rewriteCalls({ ...def, subProcesses: list.map((x) => (x.id === from ? { ...x, id: to } : x)) }, from, to);
}

export function deleteSubProcess(def: ServiceDefinition, id: string): ServiceDefinition {
  const next = rewriteCalls(def, id, undefined);
  const subProcesses = (next.subProcesses ?? []).filter((x) => x.id !== id);
  const out: ServiceDefinition = { ...next, subProcesses };
  if (!subProcesses.length) delete out.subProcesses;
  return out;
}

/** Steps (in any journey) that call this sub-process. */
export function callersOf(def: ServiceDefinition, id: string): { step: Step; in?: string }[] {
  const main = def.journey.steps.filter((s) => s.subProcess?.subProcessId === id).map((step) => ({ step }));
  const nested = (def.subProcesses ?? []).flatMap((p) => p.journey.steps.filter((s) => s.subProcess?.subProcessId === id).map((step) => ({ step, in: p.id })));
  return [...main, ...nested];
}

/** True when the sub-process has no steps other than start and end. */
export function isEmptySubProcess(p: SubProcess): boolean {
  return !p.journey.steps.some((s) => s.type !== 'start' && s.type !== 'end');
}

/**
 * The definition as seen while editing sub-process `id`: its journey becomes def.journey.
 * The case status list stays the service's own (journey.statusModel of the main journey).
 */
export function scopeTo(def: ServiceDefinition, id: string | undefined): ServiceDefinition {
  const p = id ? def.subProcesses?.find((x) => x.id === id) : undefined;
  if (!p) return def;
  const journey: Journey = { ...p.journey };
  if (def.journey.statusModel) journey.statusModel = def.journey.statusModel;
  else delete journey.statusModel;
  return { ...def, journey };
}

/**
 * Writes a scoped definition (from scopeTo + edits) back: its journey goes into the sub-process,
 * the status list goes back onto the main journey, everything else is kept as edited.
 */
export function unscope(original: ServiceDefinition, scoped: ServiceDefinition, id: string | undefined): ServiceDefinition {
  if (!id || !original.subProcesses?.some((x) => x.id === id)) return scoped;
  const { statusModel, ...subJourney } = scoped.journey;
  const main: Journey = { ...original.journey };
  if (statusModel) main.statusModel = statusModel;
  else delete main.statusModel;
  return {
    ...scoped,
    journey: main,
    subProcesses: (scoped.subProcesses ?? original.subProcesses).map((x) => (x.id === id ? { ...x, journey: subJourney } : x)),
  };
}
