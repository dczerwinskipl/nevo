import { useState } from 'react';

import type { Role } from '../api';
import { isChanged } from './roleDraft';

export interface RoleDraft {
  allowed: ReadonlySet<string>;
  changed: boolean;
  allow: (permissions: ReadonlySet<string>) => void;
  reset: () => void;
}

/** What the role will allow once it is saved. A saved change starts again from what IAM has now. */
export function useRoleDraft(role?: Role): RoleDraft {
  const version = role && `${role.roleId} ${role.permissions.join()}`;
  const [draft, setDraft] = useState<{ allowed: ReadonlySet<string>; version?: string }>();
  const allowed = draft && draft.version === version ? draft.allowed : new Set(role?.permissions);

  return {
    allowed,
    changed: role !== undefined && isChanged(role, allowed),
    allow: (next) => setDraft({ allowed: next, version }),
    reset: () => setDraft(undefined),
  };
}
