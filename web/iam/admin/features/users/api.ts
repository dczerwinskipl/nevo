import { http } from '../../shared/api/http';

export const createAccount = (accountId: string, userName: string, email: string) =>
  http.post<void>('/accounts', { accountId, userName, email });

export const changeAccount = (
  change: 'deactivate' | 'reactivate' | 'delete' | 'reset-password' | 'reset-mfa' | 'revoke-sessions',
  accountId: string,
) => http.post<void>(`/accounts/${change}`, { accountId });
