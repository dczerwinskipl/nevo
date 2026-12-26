import { readAll } from '../../../shared/api/pages';

export interface Client {
  clientId: string;
  displayName: string | null;
  type: string | null;
  grantTypes: string[];
  redirectUris: string[];
  postLogoutRedirectUris: string[];
}

export const listClients = () => readAll<Client>('/clients');
