import { readAll } from '../../../shared/api/pages';

export interface Account {
  accountId: string;
  userName: string | null;
  email: string | null;
  isDeactivated: boolean;
  isLockedOut: boolean;
  mfaEnabled: boolean;
}

export const listAccounts = () => readAll<Account>('/accounts');
