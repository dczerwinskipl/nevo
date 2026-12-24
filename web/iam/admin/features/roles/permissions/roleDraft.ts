/** Only what the reader changed: true for a permission they added, false for one they took away. */
export type RoleChanges = ReadonlyMap<string, boolean>;

/** The permissions IAM has now, with the changes on top. */
export const withChanges = (permissions: readonly string[], changes: RoleChanges): ReadonlySet<string> =>
  new Set([
    ...permissions.filter((id) => changes.get(id) !== false),
    ...[...changes].filter(([, allowed]) => allowed).map(([id]) => id),
  ]);

/** Chooses `next` out of the permissions of one application, the others stay as they were. */
export function choose(
  permissions: readonly string[],
  changes: RoleChanges,
  application: readonly string[],
  next: readonly string[],
): RoleChanges {
  const result = new Map(changes);
  for (const id of application) {
    const allowed = next.includes(id);
    if (allowed === permissions.includes(id)) {
      result.delete(id);
    } else {
      result.set(id, allowed);
    }
  }

  return result;
}

/** A change that somebody else made in the meantime is none any more. */
export const isChanged = (permissions: readonly string[], changes: RoleChanges) =>
  [...changes].some(([id, allowed]) => permissions.includes(id) !== allowed);
