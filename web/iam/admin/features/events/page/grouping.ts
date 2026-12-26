import type { AuditEntry } from '../read-model';
import { lockedOut, refused } from '../rules';

export const HOUR = 3_600_000;

export interface Happening {
  entry: AuditEntry;
  about: string[];
  count: number;
  /** When the first of the repeated events was. */
  since: string;
}

/** The same thing again within an hour is one row, and so are a lock and the attempts that led to it. */
export function groupEvents(entries: AuditEntry[], about: (entry: AuditEntry) => string[]): Happening[] {
  const rows: Happening[] = [];
  const last = new Map<string | null, Happening>();
  for (const entry of entries) {
    const row = last.get(entry.target);
    const text = about(entry);
    const near = row && Date.parse(row.since) - Date.parse(entry.recordedAt) < HOUR;
    const again =
      row?.entry.action === entry.action && row.about.join() === text.join() && entry.action !== lockedOut;
    const attempt = row?.entry.action === lockedOut && refused.test(entry.action);
    if (near && (again || attempt)) {
      row.count++;
      row.since = entry.recordedAt;
    } else if (near && entry.action === lockedOut && refused.test(row.entry.action)) {
      // The last attempt is in the log after the lock it caused.
      row.entry = { ...entry, recordedAt: row.entry.recordedAt };
    } else {
      const next = {
        entry,
        about: text,
        count: entry.action === lockedOut ? 0 : 1,
        since: entry.recordedAt,
      };
      rows.push(next);
      last.set(entry.target, next);
    }
  }

  return rows;
}
