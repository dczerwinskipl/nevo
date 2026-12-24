import { defineMessages } from '../shared/i18n';
import type { Client } from './features/applications/api';
import type { AuditEntry } from './features/events/api';
import type { Permission } from './features/roles/api';

/**
 * PoC only: what the screens show and the API does not have. Nothing here is true. When IAM returns one of these, its function
 * goes away; when this file is empty, the console shows real data only.
 */

const HOUR = 3_600_000;

const opened = Date.now();

const number = (text: string) =>
  [...text].reduce((sum, letter) => (sum * 31 + letter.charCodeAt(0)) % 9973, 7);

/** IAM has no description of a role. */
export const roleDescription = (roleId: string) => `madeUp.role.${roleId.replace(/[.-]/g, '_')}`;

/** IAM does not store when an application asked for a token. Only the console and the example applications were used. */
const used: Record<string, number> = {
  'iam-admin': 0,
  'nordwind-documents': 27,
  'nordwind-erp': 1,
  'nordwind-invoices': 3,
  'nordwind-reports': 120,
};

export const lastUsed = ({ clientId }: Client) =>
  clientId in used ? new Date(opened - used[clientId]! * HOUR).toISOString() : undefined;

/** How long a link to set a password works. The host decides, the API does not say; this is the default of IAM. */
export const mayHaveExpired = (linkSentAt: string) => Date.now() - Date.parse(linkSentAt) > HOUR;

/** The log does not say which application a user signed in to. */
export function signedInTo({ action, id, target }: AuditEntry, clients: Client[]): Client | undefined {
  if (action !== 'authentication.succeeded') {
    return undefined;
  }
  const console = clients.find(({ clientId }) => clientId === 'iam-admin');
  const others = clients.filter((client) => client !== console && client.redirectUris.length > 0);

  return target === 'user:admin' ? console : (others[number(id) % others.length] ?? console);
}

/** The catalog has groups of permissions, but no link from a group to the application that checks them. */
export const applicationOf = ({ group, permission }: Pick<Permission, 'group' | 'permission'>) =>
  permission.startsWith('reports.')
    ? 'Raporty'
    : group === 'IAM'
      ? 'nevo Identity'
      : (group ?? 'nevo Identity');

export const applicationOfClient = ({ clientId, displayName }: Client) =>
  clientId === 'iam-admin' ? 'nevo Identity' : (displayName ?? clientId);

export const madeUpMessages = defineMessages({
  en: {
    madeUp: {
      role: {
        accounting: 'Creates and edits invoices',
        invoice_approval: 'Approves and rejects invoices',
        sales: 'Views invoices',
        management: 'Views and approves invoices, downloads reports',
        iam_administrator: 'Manages users, roles and applications',
      },
    },
  },
  pl: {
    madeUp: {
      role: {
        accounting: 'Wystawia i poprawia faktury',
        invoice_approval: 'Zatwierdza i odrzuca faktury',
        sales: 'Przegląda faktury',
        management: 'Przegląda i zatwierdza faktury, pobiera raporty',
        iam_administrator: 'Zarządza użytkownikami, rolami i aplikacjami',
      },
    },
  },
});
