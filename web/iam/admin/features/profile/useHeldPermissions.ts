import { applicationOf } from '../../made-up';
import { useFormat } from '../../shared/format';
import { currentProfile } from '../../shared/profile';
import { mergeHeld } from '../access/read-model';

/** What the signed-in user may do, by application. Each permission is there once for the same scope. */
export function useHeldPermissions() {
  const format = useFormat();

  return mergeHeld(
    currentProfile().permissions,
    ({ permission }) => permission,
    ({ permission, scope }) => `${permission} ${JSON.stringify(scope)}`,
  )
    .map(({ scope, sources }) => ({
      ...sources[0]!,
      scope,
      application: applicationOf(sources[0]!),
      name: format.permission(sources[0]!),
    }))
    .sort((a, b) => a.application.localeCompare(b.application) || a.name.localeCompare(b.name));
}
