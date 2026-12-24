import { http } from '../../shared/api/http';

export interface Account {
  accountId: string;
  userName: string | null;
  email: string | null;
  isDeactivated: boolean;
  isLockedOut: boolean;
  mfaEnabled: boolean;
}

export const listAccounts = () => http.get<Account[]>('/accounts', { params: { take: 500 } });

export const createAccount = (accountId: string, userName: string, email: string) =>
  http.post<void>('/accounts', { accountId, userName, email });

export const changeAccount = (
  change: 'deactivate' | 'reactivate' | 'delete' | 'reset-password' | 'reset-mfa' | 'revoke-sessions',
  accountId: string,
) => http.post<void>(`/accounts/${change}`, { accountId });
