import type { Role } from '../api';

export const isChanged = ({ permissions }: Role, allowed: ReadonlySet<string>) =>
  allowed.size !== permissions.length || permissions.some((id) => !allowed.has(id));

/** Chooses `next` out of the permissions of one application, the others stay as they were. */
export const allowOf = (allowed: ReadonlySet<string>, application: readonly string[], next: string[]) =>
  new Set([...[...allowed].filter((id) => !application.includes(id)), ...next]);
