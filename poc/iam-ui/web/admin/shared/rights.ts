import { http, statusOf } from './api/http';

/** What the console reads, and the permission each of them needs. */
const reads = {
  users: { permission: 'iam.accounts.read', path: '/accounts', params: { take: 1 } },
  applications: { permission: 'iam.clients.manage', path: '/clients', params: { take: 1 } },
  roles: { permission: 'iam.roles.read', path: '/roles', params: {} },
  permissions: { permission: 'iam.catalog.read', path: '/catalog', params: {} },
  access: { permission: 'iam.access.read', path: '/access', params: { kind: 'user', id: '-' } },
  events: { permission: 'iam.audit.read', path: '/audit', params: { take: 1 } },
};

export type Right = keyof typeof reads;

export const permissionFor = (right: Right) => reads[right].permission;

const refusals = new Map<Right, Error>();

/**
 * The API does not say what the signed-in user may do, so the console asks for a little of everything once, when it starts.
 * IAM logs a refused read, so nothing that was refused is asked for again.
 */
export async function loadRights(): Promise<void> {
  await Promise.all(
    (Object.keys(reads) as Right[]).map(async (right) => {
      try {
        await http.get(reads[right].path, { params: reads[right].params });
      } catch (error) {
        // Any other failure is shown by the page that needs the data.
        if (statusOf(error) === 403) {
          refusals.set(right, error as Error);
        }
      }
    }),
  );
}

export const may = (...rights: Right[]) => rights.every((right) => !refusals.has(right));

/** A read that fails at once, with the answer IAM gave at the start, when the user has no right to it. */
export const reading =
  <Data>(right: Right, read: () => Promise<Data>) =>
  (): Promise<Data> => {
    const refusal = refusals.get(right);

    return refusal ? Promise.reject(refusal) : read();
  };
