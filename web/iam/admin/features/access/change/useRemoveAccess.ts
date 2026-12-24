import { useQueryClient } from '@tanstack/react-query';
import { useRef } from 'react';

import { revokeAssignment, revokeGrant } from '../api';
import type { GivenAccess } from '../given';

/** Takes away everything that gives a role or a permission. A second try after a refusal goes on with what is left. */
export function useRemoveAccess({ kind, sourceIds }: GivenAccess) {
  const queries = useQueryClient();
  const left = useRef(sourceIds);

  return async () => {
    try {
      while (left.current.length) {
        const [next, ...others] = left.current;
        await (kind === 'role' ? revokeAssignment : revokeGrant)(next!);
        left.current = others;
      }
    } finally {
      // Also after a refusal: a part of it may be gone already.
      void queries.invalidateQueries();
    }
  };
}
