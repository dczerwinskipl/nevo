import { http } from '../../../shared/api/http';

export interface Account {
  accountId: string;
  userName: string | null;
  email: string | null;
  isDeactivated: boolean;
  isLockedOut: boolean;
  mfaEnabled: boolean;
}

export const listAccounts = () => http.get<Account[]>('/accounts', { params: { take: 500 } });
