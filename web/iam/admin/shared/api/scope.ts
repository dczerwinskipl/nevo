export interface Subject {
  kind: string;
  id: string;
}

const USER = 'user:';

/** How the event log names a user. */
export const userTarget = (id: string) => USER + id;

/** The user that a target of the event log names. */
export const userIdOf = (target: string | null) =>
  target?.startsWith(USER) ? target.slice(USER.length) : undefined;

export interface Scope {
  dimensions: Record<string, { values: string[] | null; unrestricted: boolean }>;
}
