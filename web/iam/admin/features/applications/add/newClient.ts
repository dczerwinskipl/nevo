import { freeId } from '../../../shared/freeId';
import { areAddresses, linesOf } from '../addresses/addresses';
import type { registerClient } from '../api';
import type { ClientKind } from '../client';

export interface ApplicationDraft {
  name: string;
  /** Without one the id is made of the name. */
  typedId?: string;
  kind: ClientKind;
  signedIn: string;
  signedOut: string;
}

type NewClient = Parameters<typeof registerClient>[0];

/** What IAM is asked to register. A service signs in without a user, so it has no addresses. */
export function newClient(
  { kind, name, signedIn, signedOut, typedId }: ApplicationDraft,
  taken?: string[],
): NewClient {
  const service = kind === 'service';

  return {
    clientId: typedId ?? freeId(name, taken),
    displayName: name.trim(),
    confidential: kind !== 'browser',
    grantTypes: [service ? 'client_credentials' : 'authorization_code'],
    redirectUris: service ? [] : linesOf(signedIn),
    postLogoutRedirectUris: service ? [] : linesOf(signedOut),
  };
}

export const isReady = (
  { clientId, displayName, postLogoutRedirectUris, redirectUris }: NewClient,
  kind: ClientKind,
) =>
  displayName !== '' &&
  clientId !== '' &&
  areAddresses([...redirectUris, ...postLogoutRedirectUris]) &&
  (kind === 'service' || redirectUris.length > 0);
