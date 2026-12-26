import { useState } from 'react';

import type { Scope } from '../../../shared/api/scope';
import { isComplete, limitsOf, type ScopeLimits, toScope } from './scopeLimits';

export interface ScopeDraft {
  dimensions: readonly string[];
  limits: ScopeLimits;
  ready: boolean;
  scope: Scope;
  /** Without values there is no limit. */
  limit: (dimension: string, values?: string[]) => void;
}

/** Where an access will apply. The dimensions come from the permissions, so an application brings its own. */
export function useScopeDraft(dimensions: readonly string[], initial?: Scope): ScopeDraft {
  const [limits, setLimits] = useState(() => limitsOf(initial));

  return {
    dimensions,
    limits,
    ready: isComplete(dimensions, limits),
    scope: toScope(dimensions, limits),
    limit: (dimension, values) => setLimits((current) => ({ ...current, [dimension]: values })),
  };
}
