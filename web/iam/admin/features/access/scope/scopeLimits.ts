import type { Scope } from '../../../shared/api/scope';

/** The chosen values of each dimension, for example of the company. Undefined is no limit. */
export type ScopeLimits = Readonly<Record<string, string[] | undefined>>;

export const limitsOf = (scope?: Scope): ScopeLimits =>
  Object.fromEntries(
    Object.entries(scope?.dimensions ?? {}).map(([id, { unrestricted, values }]) => [
      id,
      unrestricted ? undefined : (values ?? []),
    ]),
  );

export const toScope = (dimensions: readonly string[], limits: ScopeLimits): Scope => ({
  dimensions: Object.fromEntries(
    dimensions.map((id) => [id, { values: limits[id] ?? null, unrestricted: limits[id] === undefined }]),
  ),
});

/** A limit without a value would be an access to nothing. */
export const isComplete = (dimensions: readonly string[], limits: ScopeLimits) =>
  dimensions.every((id) => limits[id] === undefined || limits[id].length > 0);
