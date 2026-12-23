import {
  AppBackground,
  Button,
  Field,
  InlineNote,
  Link,
  PasswordInput,
  Separator,
  TextInput,
  Typography,
  WorkspaceSurface,
} from '@nevo/ui';
import { Copy, Smartphone, type LucideIcon } from 'lucide-react';
import type { ReactNode } from 'react';

import { defaultNevoBrand } from '../shared/from-specflow/NevoBrandLogo';
import { StandaloneLocaleMenu } from '../shared/from-specflow/LocaleMenu';
import { ProductLogo } from '../shared/ProductLogo';
import qr from './qr.svg?raw';
import { t } from './text';

/** The application the user came from. Not in the login contract yet: see the notes. */
const APPLICATION = t('Faktury', 'Invoices');

/** The block hangs from one top line, where a sign-in card is centred on any screen height, so the logo, the title and the first field do not move between steps. */
export function AuthFrame({ children }: { children: ReactNode }) {
  return (
    <AppBackground
      brandPrimary={defaultNevoBrand.coreColor}
      className="flex min-h-dvh flex-col items-center px-4 pt-6 pb-10 sm:pt-[max(2rem,calc(50vh-19rem))]"
    >
      <div className="flex w-full max-w-106 items-center justify-between pb-6 sm:px-8">
        <ProductLogo name="nevo Identity" size="lg" />
        <div className="-mr-2.5">
          <StandaloneLocaleMenu />
        </div>
      </div>
      <WorkspaceSurface
        as="main"
        className="w-full max-w-106 rounded-surface border border-workspace-edge p-6 sm:p-8"
      >
        {children}
      </WorkspaceSurface>
    </AppBackground>
  );
}

export const MicrosoftMark = (({ className }: { className?: string }) => (
  <svg aria-hidden="true" className={className} viewBox="0 0 21 21">
    <path d="M0 0h10v10H0z" fill="#f25022" />
    <path d="M11 0h10v10H11z" fill="#7fba00" />
    <path d="M0 11h10v10H0z" fill="#00a4ef" />
    <path d="M11 11h10v10H11z" fill="#ffb900" />
  </svg>
)) as unknown as LucideIcon;

function Step({
  children,
  description,
  title,
}: {
  children: ReactNode;
  description: ReactNode;
  title: string;
}) {
  return (
    <div className="grid gap-6">
      <div className="grid gap-2">
        <Typography as="h1" variant="title-lg">
          {title}
        </Typography>
        <Typography className="text-content-secondary" variant="body-md">
          {description}
        </Typography>
      </div>
      {children}
    </div>
  );
}

export function SignIn({ company = true, failed = false }: { company?: boolean; failed?: boolean }) {
  return (
    <Step
      title={t('Zaloguj się', 'Sign in')}
      description={t(`Aby przejść do aplikacji ${APPLICATION}`, `To continue to ${APPLICATION}`)}
    >
      {company ? (
        <div className="grid gap-6">
          <Button leadingIcon={MicrosoftMark} variant="secondary" width="full">
            {t('Zaloguj się przez Microsoft', 'Sign in with Microsoft')}
          </Button>
          <div className="flex items-center gap-3">
            <Separator className="flex-1" />
            <Typography className="text-content-secondary" variant="body-sm">
              {t('lub', 'or')}
            </Typography>
            <Separator className="flex-1" />
          </div>
        </div>
      ) : null}
      <form className="grid gap-6" onSubmit={(event) => event.preventDefault()}>
        {failed ? (
          <InlineNote role="alert" tone="danger">
            {t(
              'Nieprawidłowe dane logowania.',
              'Incorrect username, email or password.',
            )}
          </InlineNote>
        ) : null}
        <div className="grid gap-5">
          <Field>
            <Field.Label>{t('Nazwa użytkownika lub e-mail', 'Username or email')}</Field.Label>
            <TextInput autoComplete="username" defaultValue={failed ? 'k.brzezinska' : ''} />
          </Field>
          <div className="grid justify-items-start gap-2">
            <Field className="w-full">
              <Field.Label>{t('Hasło', 'Password')}</Field.Label>
              <PasswordInput autoComplete="current-password" />
            </Field>
            <Typography as="div" variant="body-sm">
              <Link href="#">{t('Nie pamiętasz hasła?', 'Forgot your password?')}</Link>
            </Typography>
          </div>
        </div>
        <Button type="submit" width="full">
          {t('Zaloguj się', 'Sign in')}
        </Button>
      </form>
    </Step>
  );
}

const code = (label: string, input: object) => (
  <Field>
    <Field.Label>{label}</Field.Label>
    <TextInput autoComplete="one-time-code" {...input} />
  </Field>
);

export function MfaCode() {
  return (
    <Step
      title={t('Weryfikacja MFA', 'MFA verification')}
      description={t(
        'Wprowadź kod z aplikacji uwierzytelniającej.',
        'Enter the code from your authenticator app.',
      )}
    >
      <form className="grid gap-6" onSubmit={(event) => event.preventDefault()}>
        {code(t('Kod weryfikacyjny', 'Verification code'), { inputMode: 'numeric' })}
        <Button type="submit" width="full">
          {t('Kontynuuj', 'Continue')}
        </Button>
      </form>
      <Typography as="div" variant="body-sm">
        <Link href="#">{t('Użyj kodu odzyskiwania', 'Use a recovery code')}</Link>
      </Typography>
    </Step>
  );
}

export function RecoveryCodeEntry() {
  return (
    <Step
      title={t('Kod odzyskiwania', 'Recovery code')}
      description={t(
        'Wprowadź jeden z zapisanych kodów.',
        'Enter one of the codes you saved.',
      )}
    >
      <form className="grid gap-6" onSubmit={(event) => event.preventDefault()}>
        {code(t('Kod odzyskiwania', 'Recovery code'), { autoComplete: 'off' })}
        <Button type="submit" width="full">
          {t('Kontynuuj', 'Continue')}
        </Button>
      </form>
      <div className="grid gap-2">
        <Typography className="text-content-secondary" variant="body-sm">
          {t(
            'Nie masz kodów? Skontaktuj się z administratorem.',
            'No codes? Contact your administrator.',
          )}
        </Typography>
        <Typography as="div" variant="body-sm">
          <Link href="#">{t('Użyj aplikacji uwierzytelniającej', 'Use your authenticator app')}</Link>
        </Typography>
      </div>
    </Step>
  );
}

const SECRET = 'JBSW Y3DP EHPK 3PXP JBSW Y3DP EHPK 3PXP';

/** One numbered step: the number hangs in its own column, everything of the step starts on one edge. */
function NumberedStep({ children, number, title }: { children: ReactNode; number: number; title: string }) {
  return (
    <li className="grid grid-cols-[1rem_minmax(0,1fr)] gap-x-3 gap-y-3">
      <Typography className="text-content-secondary" variant="title-sm">
        {number}
      </Typography>
      <Typography as="h2" variant="title-sm">
        {title}
      </Typography>
      <div className="col-start-2 grid min-w-0 gap-4">{children}</div>
    </li>
  );
}

export function MfaSetup() {
  return (
    <Step
      title={t('Skonfiguruj MFA', 'Set up MFA')}
      description={t(
        'Przy logowaniu podasz też kod z aplikacji w telefonie.',
        'When you sign in, you will also enter a code from an app on your phone.',
      )}
    >
      <form className="grid gap-6" onSubmit={(event) => event.preventDefault()}>
        <ol className="m-0 grid list-none gap-8 p-0">
          <NumberedStep
            number={1}
            title={t('Dodaj konto w aplikacji uwierzytelniającej', 'Add the account to your authenticator app')}
          >
            <Typography className="text-content-secondary" variant="body-sm">
              {t(
                'Na przykład Google Authenticator lub Microsoft Authenticator.',
                'For example Google Authenticator or Microsoft Authenticator.',
              )}
            </Typography>
            {/* On a phone the app opens from the button: there is nothing to scan the code with. */}
            <div className="grid gap-2 sm:hidden">
              <Button leadingIcon={Smartphone} variant="secondary" width="full">
                {t('Otwórz aplikację', 'Open the app')}
              </Button>
              <Typography as="div" variant="body-sm">
                <Link href="#">{t('Pokaż kod QR', 'Show the QR code')}</Link>
              </Typography>
            </div>
            <div className="grid items-start gap-4 sm:grid-cols-[10rem_minmax(0,1fr)]">
              <div
                aria-label={t('Kod QR', 'QR code')}
                className="hidden size-40 rounded-control bg-white p-2 sm:block [&>svg]:block"
                dangerouslySetInnerHTML={{ __html: qr }}
                role="img"
              />
              <div className="grid justify-items-start gap-2">
                <Typography className="text-content-secondary" variant="body-sm">
                  {t('Lub wprowadź klucz:', 'Or enter this key:')}
                </Typography>
                <Typography as="code" className="max-w-40 text-content-primary" variant="code-md">
                  {SECRET}
                </Typography>
                <Button leadingIcon={Copy} size="sm" variant="secondary">
                  {t('Kopiuj', 'Copy')}
                </Button>
              </div>
            </div>
          </NumberedStep>
          <NumberedStep number={2} title={t('Wprowadź kod weryfikacyjny', 'Enter the verification code')}>
            <TextInput
              aria-label={t('Kod weryfikacyjny', 'Verification code')}
              autoComplete="one-time-code"
              inputMode="numeric"
            />
          </NumberedStep>
        </ol>
        <Button type="submit" width="full">
          {t('Włącz MFA', 'Turn on MFA')}
        </Button>
      </form>
    </Step>
  );
}

const CODES = [
  '7KQ2M-XW9PD', 'H4TNC-2RV8J', 'B9FYG-QK3HT', 'M6XPR-7WDCN', 'V3JKT-9BHMQ',
  'P8CWN-FY4RX', 'D2GHV-6TQKB', 'R7MBJ-XN8PF', 'K5WYQ-3CTDG', 'T9NHX-V2KRM',
];

export function RecoveryCodes() {
  return (
    <Step
      title={t('Kody odzyskiwania', 'Recovery codes')}
      description={t(
        'Każdy kod pozwala raz zalogować się bez aplikacji. Zapisz je teraz, nie pojawią się ponownie.',
        'Each code lets you sign in once without your app. Save them now, they will not appear again.',
      )}
    >
      <div className="grid gap-5">
        <ul className="m-0 grid list-none grid-cols-2 gap-x-6 gap-y-0.5 p-0">
          {CODES.map((code) => (
            <li key={code}>
              <Typography as="code" variant="code-md">
                {code}
              </Typography>
            </li>
          ))}
        </ul>
        <div className="flex gap-2">
          <Button leadingIcon={Copy} size="sm" variant="secondary">
            {t('Kopiuj', 'Copy')}
          </Button>
          <Button leadingIcon="download" size="sm" variant="secondary">
            {t('Pobierz', 'Download')}
          </Button>
        </div>
      </div>
      <Button width="full">{t('Kontynuuj', 'Continue')}</Button>
    </Step>
  );
}

export function Forgot() {
  return (
    <Step
      title={t('Nie pamiętasz hasła?', 'Forgot your password?')}
      description={t(
        'Wyślemy Ci link do ustawienia nowego hasła.',
        'We will email you a link to set a new one.',
      )}
    >
      <form className="grid gap-6" onSubmit={(event) => event.preventDefault()}>
        <Field>
          <Field.Label>{t('Nazwa użytkownika lub e-mail', 'Username or email')}</Field.Label>
          <TextInput autoComplete="username" />
        </Field>
        <Button type="submit" width="full">
          {t('Wyślij link', 'Send link')}
        </Button>
      </form>
      <Typography as="div" variant="body-sm">
        <Link href="#">{t('Powrót do logowania', 'Back to sign in')}</Link>
      </Typography>
    </Step>
  );
}
