import type { ServiceDefinition } from '@/generated/serviceDefinition';
import type { SimulationInput, SimulationResult } from './types';

const base = import.meta.env.VITE_API_BASE ?? '';

/** POST /api/simulations/run. Kept in the feature folder; the shared client is owned by Foundation. */
export async function runSimulation(definition: ServiceDefinition, input: SimulationInput): Promise<SimulationResult> {
  const res = await fetch(`${base}/api/simulations/run`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ definition, input }),
  });
  if (!res.ok) {
    let detail = '';
    try {
      detail = ((await res.json()) as { error?: string }).error ?? '';
    } catch {
      /* not JSON */
    }
    throw new Error(detail || `Simulation failed: HTTP ${res.status}`);
  }
  return (await res.json()) as SimulationResult;
}
