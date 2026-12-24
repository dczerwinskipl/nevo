import type { ComponentType } from 'react';

import type { LoginScreen, ScreenKind } from './contract';
import { AuthFrame } from './layout/AuthFrame';
import { MfaSetup } from './mfa/MfaSetup';
import { MfaStart } from './mfa/MfaStart';
import { RecoveryCodes } from './mfa/RecoveryCodes';
import { ForgotPassword } from './password/ForgotPassword';
import { PasswordChanged } from './password/PasswordChanged';
import { ResetPassword } from './password/ResetPassword';
import { SignIn } from './sign-in/SignIn';
import { TwoFactor } from './sign-in/TwoFactor';
import { SignOut } from './sign-out/SignOut';

const screens: Record<ScreenKind, ComponentType<{ screen: LoginScreen }>> = {
  login: SignIn,
  'two-factor': TwoFactor,
  'forgot-password': ForgotPassword,
  'reset-password': ResetPassword,
  'password-changed': PasswordChanged,
  'mfa-start': MfaStart,
  'mfa-confirm': MfaSetup,
  'recovery-codes': RecoveryCodes,
  logout: SignOut,
};

export function LoginApp({ screen }: { screen: LoginScreen }) {
  const Screen = screens[screen.kind];

  return (
    <AuthFrame brand={screen.brand}>
      <Screen screen={screen} />
    </AuthFrame>
  );
}
