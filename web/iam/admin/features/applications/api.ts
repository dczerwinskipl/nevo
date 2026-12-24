import { http } from '../../shared/api/http';

/** The answer is the only place that ever has the secret. */
export interface Secret {
  clientId: string;
  clientSecret: string | null;
}

export const registerClient = (client: {
  clientId: string;
  displayName: string;
  confidential: boolean;
  grantTypes: string[];
  redirectUris: string[];
  postLogoutRedirectUris: string[];
}) => http.post<Secret>('/clients', { ...client, scopes: [] });

export const rotateSecret = (clientId: string) => http.post<Secret>('/clients/rotate-secret', { clientId });

export const changeRedirects = (clientId: string, redirectUris: string[]) =>
  http.post<void>('/clients/redirect-uris', { clientId, redirectUris });

export const deleteClient = (clientId: string) => http.post<void>('/clients/delete', { clientId });
