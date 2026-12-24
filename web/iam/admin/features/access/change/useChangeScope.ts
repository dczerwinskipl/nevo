import { useState } from 'react';

import type { Scope } from '../../../shared/api/scope';
import { assignRole, grantPermission } from '../api';
import type { GivenAccess } from '../given';
import { useRemoveAccess } from './useRemoveAccess';

/** The API cannot change where an access applies, so the new one comes before the old one goes. */
export function useChangeScope(userId: string, access: GivenAccess) {
  const removeOld = useRemoveAccess(access);
  const [added, setAdded] = useState(false);

  return {
    /** Only the old one is left to remove: a second try does not add the new one again. */
    added,
    change: async (scope: Scope) => {
      if (!added) {
        await (access.kind === 'role' ? assignRole : grantPermission)(userId, access.id, scope);
        setAdded(true);
      }
      await removeOld();
    },
  };
}
