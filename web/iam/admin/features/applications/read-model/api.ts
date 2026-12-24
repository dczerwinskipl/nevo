import { http } from '../../../shared/api/http';

export interface Client {
  clientId: string;
  displayName: string | null;
  type: string | null;
  grantTypes: string[];
  redirectUris: string[];
  postLogoutRedirectUris: string[];
}

export const listClients = () => http.get<Client[]>('/clients', { params: { take: 500 } });
