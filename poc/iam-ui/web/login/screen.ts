/**
 * The contract between the identity host and any login UI. The host renders this model into the
 * page; the UI answers with an ordinary form POST to `action`, including every `hidden` field.
 */
export interface LoginScreen {
  readonly kind:
    | 'login'
    | 'two-factor'
    | 'forgot-password'
    | 'reset-password'
    | 'password-changed'
    | 'mfa-start'
    | 'mfa-confirm'
    | 'recovery-codes'
    | 'logout';
  readonly product: string;
  /** The registered name of the application that asked for the sign-in, when one did. */
  readonly application?: string;
  readonly action?: string;
  readonly hidden: Readonly<Record<string, string>>;
  readonly error?: string;
  readonly notice?: string;
  readonly links: { readonly login: string; readonly forgotPassword: string; readonly home: string };
  readonly sharedKey?: string;
  readonly authenticatorUri?: string;
  readonly recoveryCodes?: readonly string[];
  readonly passwordRules?: {
    readonly length: number;
    readonly uppercase: boolean;
    readonly lowercase: boolean;
    readonly digit: boolean;
    readonly symbol: boolean;
  };
}

export function readScreen(): LoginScreen {
  const element = document.getElementById('nevo-iam-screen');
  if (!element?.textContent) {
    throw new Error('The page has no login screen model.');
  }

  return JSON.parse(element.textContent) as LoginScreen;
}
