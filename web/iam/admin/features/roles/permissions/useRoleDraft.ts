import { useState } from 'react';

import type { Role } from '../api';
import { choose, isChanged, type RoleChanges, withChanges } from './roleDraft';

export interface RoleDraft {
  /** What the role will allow once it is saved. */
  allowed: ReadonlySet<string>;
  changed: boolean;
  /** Chooses `next` out of the permissions of one application. */
  choose: (application: readonly string[], next: readonly string[]) => void;
  reset: () => void;
}

const none: RoleChanges = new Map();

/** Unsaved changes of a role. They stay when the role is loaded again, also when somebody else changed it. */
export function useRoleDraft(role?: Role): RoleDraft {
  const [draft, setDraft] = useState<{ roleId?: string; changes: RoleChanges }>({ changes: none });
  const roleId = role?.roleId;
  const permissions = role?.permissions ?? [];
  const changes = draft.roleId === roleId ? draft.changes : none;

  return {
    allowed: withChanges(permissions, changes),
    changed: isChanged(permissions, changes),
    choose: (application, next) =>
      setDraft({ roleId, changes: choose(permissions, changes, application, next) }),
    // A save may end when another role is open already.
    reset: () => setDraft((current) => (current.roleId === roleId ? { changes: none } : current)),
  };
}
