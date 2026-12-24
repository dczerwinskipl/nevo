import type { AuditEntry } from '../../events/read-model';

/** The API of applications does not say when a secret was made, but the log, newest first, does. */
export const secretDateOf = (
  clientId: string,
  events: readonly Pick<AuditEntry, 'action' | 'recordedAt' | 'target'>[],
) =>
  events.find(
    ({ action, target }) => target === clientId && /^client\.(registered|secret-rotated)$/.test(action),
  )?.recordedAt;
