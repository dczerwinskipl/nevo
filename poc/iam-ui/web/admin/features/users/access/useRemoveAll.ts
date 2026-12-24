import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';

import { revokeAssignment, revokeGrant } from './api';

/** Takes away everything that gives a role or a permission. A second try after a refusal goes on with what is left. */
export function useRemoveAll(kind: 'role' | 'permission', sourceIds: readonly string[]) {
  const queries = useQueryClient();
  const [left] = useState(() => [...sourceIds]);

  return async () => {
    try {
      while (left.length) {
        await (kind === 'role' ? revokeAssignment : revokeGrant)(left[0]!);
        left.shift();
      }
    } finally {
      // Also after a refusal: a part of it may be gone already.
      void queries.invalidateQueries();
    }
  };
}
