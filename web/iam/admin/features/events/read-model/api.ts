import { http } from '../../../shared/api/http';
import type { Subject } from '../../../shared/api/scope';

export interface AuditEntry {
  id: string;
  action: string;
  outcome: string;
  actor: Subject | null;
  target: string | null;
  reasonCode: string | null;
  details: Record<string, string> | null;
  recordedAt: string;
}

/** The API gives the log oldest first and cannot filter it, so the console reads all of it, newest first. */
export async function listEvents(): Promise<AuditEntry[]> {
  const size = 1000;
  const entries = new Map<string, AuditEntry>();
  for (let from: string | undefined, page = 0; page < 20; page++) {
    const next = await http.get<AuditEntry[]>('/audit', { params: { from, take: size } });
    next.forEach((entry) => entries.set(entry.id, entry));
    if (next.length < size || next.at(-1)!.recordedAt === from) {
      break;
    }
    from = next.at(-1)!.recordedAt;
  }

  return [...entries.values()].reverse();
}
