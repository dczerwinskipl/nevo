/**
 * One login page as IAM sends it: the JSON in `#nevo-iam-screen`. The answer is an ordinary form POST
 * to `action` with every `hidden` field. docs/usage/iam-login-pages.md describes the contract.
 */
export interface LoginScreen {
  readonly contract: 1;
  readonly kind: ScreenKind;
  readonly brand: Brand;
  /** The registered name of the application that asked for the sign-in, when one did. */
  readonly application?: string;
  readonly action?: string;
  readonly hidden: Readonly<Record<string, string>>;
  readonly error?: ErrorCode;
  readonly notice?: 'reset-sent';
  readonly links: { readonly login: string; readonly forgotPassword: string; readonly home: string };
  readonly sharedKey?: string;
  readonly authenticatorUri?: string;
  readonly recoveryCodes?: readonly string[];
  readonly passwordRules?: PasswordRules;
}

export type ScreenKind =
  | 'login'
  | 'two-factor'
  | 'forgot-password'
  | 'reset-password'
  | 'password-changed'
  | 'mfa-start'
  | 'mfa-confirm'
  | 'recovery-codes'
  | 'logout';

export type ErrorCode =
  | 'sign-in-failed'
  | 'request-failed'
  | 'password-not-changed'
  | 'reset-link-invalid'
  | 'enrollment-failed'
  | 'code-not-accepted';

export interface Brand {
  readonly name: string;
  readonly logo?: { readonly light: string; readonly dark: string };
  readonly color?: string;
}

export interface PasswordRules {
  readonly length: number;
  readonly uppercase: boolean;
  readonly lowercase: boolean;
  readonly digit: boolean;
  readonly symbol: boolean;
}

export function readScreen(): LoginScreen {
  const element = document.getElementById('nevo-iam-screen');
  if (!element?.textContent) {
    throw new Error('The page has no login screen model.');
  }

  return JSON.parse(element.textContent) as LoginScreen;
}
