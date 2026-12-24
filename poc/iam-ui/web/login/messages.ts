import type { ScreenKind } from './contract';
import { layoutMessages } from './layout/messages';
import { mfaMessages } from './mfa/messages';
import { passwordMessages } from './password/messages';
import { signInMessages } from './sign-in/messages';
import { signOutMessages } from './sign-out/messages';

export const messages = [layoutMessages, signInMessages, passwordMessages, mfaMessages, signOutMessages];

/** The page title of every screen of the contract. */
export const titles: Record<ScreenKind, string> = {
  login: 'login.title',
  'two-factor': 'code.title',
  'forgot-password': 'forgot.title',
  'reset-password': 'reset.title',
  'password-changed': 'changed.title',
  'mfa-start': 'mfa.title',
  'mfa-confirm': 'mfa.title',
  'recovery-codes': 'codes.title',
  logout: 'logout.title',
};
