import { MissingPermission } from './api/http';
import { currentProfile } from './profile';

const permissions = {
  users: 'iam.accounts.read',
  manageUsers: 'iam.accounts.manage',
  applications: 'iam.clients.manage',
  roles: 'iam.roles.read',
  manageRoles: 'iam.roles.manage',
  permissions: 'iam.catalog.read',
  access: 'iam.access.read',
  manageAccess: 'iam.access.manage',
  events: 'iam.audit.read',
};

export type Right = keyof typeof permissions;

export const permissionFor = (right: Right) => permissions[right];

/** Only what the console shows and offers depends on this: IAM checks every request itself. */
export const may = (...rights: Right[]) =>
  rights.every((right) =>
    currentProfile().permissions.some(({ permission }) => permission === permissions[right]),
  );

/** A read that fails without a request when the user has no right to it: IAM would refuse and log it. */
export const reading =
  <Data>(right: Right, read: () => Promise<Data>) =>
  (): Promise<Data> =>
    may(right) ? read() : Promise.reject(new MissingPermission(permissions[right]));
