import type { Scope } from '../../shared/api/scope';
import type { Access, Assignment } from './api';
import type { Held } from './held';

/** A role or a permission given to a user, however many times: what a row shows and a dialog changes. */
export interface GivenAccess {
  id: string;
  kind: 'role' | 'permission';
  name: string;
  scope: Scope;
  sourceIds: string[];
  /** Assigned again a role would lose its restrictions and give more, so the console does not change where it applies. */
  restricted: boolean;
}

export const givenRole = ({ id, scope, sources }: Held<Assignment>, name: string): GivenAccess => ({
  id,
  kind: 'role',
  name,
  scope,
  sourceIds: sources.map(({ assignmentId }) => assignmentId),
  restricted: sources.some(({ restrictions }) => Object.keys(restrictions).length > 0),
});

export const givenPermission = (
  { id, scope, sources }: Held<Access['grants'][number]>,
  name: string,
): GivenAccess => ({
  id,
  kind: 'permission',
  name,
  scope,
  sourceIds: sources.map(({ grantId }) => grantId),
  restricted: false,
});

export const canChangeScope = ({ restricted, scope }: GivenAccess) =>
  Object.keys(scope.dimensions).length > 0 && !restricted;
