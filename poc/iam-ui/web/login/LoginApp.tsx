import {
  Button,
  Field,
  InlineNote,
  Link,
  PasswordInput,
  TextInput,
  Typography,
  linkVariants,
} from '@nevo/ui';
import { Copy, Smartphone } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { renderSVG } from 'uqr';

import { AuthFrame } from './AuthFrame';
import type { LoginScreen } from './screen';

export function LoginApp({ screen }: { screen: LoginScreen }) {
  return (
    <AuthFrame product={screen.product}>
      <Screen screen={screen} />
    </AuthFrame>
  );
}

function Screen({ screen }: { screen: LoginScreen }) {
  const { t, i18n } = useTranslation();
  const [recovery, setRecovery] = useState(false);
  const [withCode, setWithCode] = useState(false);

  switch (screen.kind) {
    case 'login':
      return (
        <Step
          description={
            screen.application
              ? t('login.to', { application: screen.application })
              : t('login.description')
          }
          title={t('login.title')}
        >
          <ScreenForm screen={screen} submit={t('login.submit')}>
            <TextField autoComplete="username" label={t('field.userName')} name="UserName" />
            <div className="grid justify-items-start gap-2">
              <PasswordField autoComplete="current-password" label={t('field.password')} />
              <TextLink href={screen.links.forgotPassword}>{t('login.forgot')}</TextLink>
            </div>
          </ScreenForm>
        </Step>
      );
    case 'two-factor': {
      // IAM takes both kinds of code in one field; the user sees one of them at a time.
      const kind = recovery ? 'recovery' : 'code';

      return (
        <Step description={t(`${kind}.description`)} title={t(`${kind}.title`)}>
          <ScreenForm key={kind} screen={screen} submit={t('continue')}>
            <TextField
              autoComplete={recovery ? 'off' : 'one-time-code'}
              inputMode={recovery ? undefined : 'numeric'}
              label={t(`${kind}.field`)}
              name="Code"
            />
          </ScreenForm>
          <div className="grid gap-2">
            {recovery ? <Quiet>{t('recovery.none')}</Quiet> : null}
            <Switch onPress={() => setRecovery(!recovery)}>{t(`${kind}.other`)}</Switch>
          </div>
        </Step>
      );
    }
    case 'forgot-password':
      return screen.notice ? (
        <Step description={t(`notice.${screen.notice}`)} title={t('sent.title')}>
          <TextLink href={screen.links.login}>{t('back')}</TextLink>
        </Step>
      ) : (
        <Step description={t('forgot.description')} title={t('forgot.title')}>
          <ScreenForm screen={screen} submit={t('forgot.submit')}>
            <TextField autoComplete="username" label={t('field.userNameOrEmail')} name="UserName" />
          </ScreenForm>
          <TextLink href={screen.links.login}>{t('back')}</TextLink>
        </Step>
      );
    case 'reset-password':
      return (
        <Step description={passwordRules(screen, t, i18n.language)} title={t('reset.title')}>
          <ScreenForm screen={screen} submit={t('reset.submit')}>
            <PasswordField autoComplete="new-password" label={t('field.newPassword')} />
          </ScreenForm>
        </Step>
      );
    case 'password-changed':
      return (
        <Step description={t('changed.description')} title={t('changed.title')}>
          <Button width="full" onClick={() => location.assign(screen.links.home)}>
            {t('login.submit')}
          </Button>
        </Step>
      );
    case 'mfa-start':
      return (
        <Step description={t('mfa.start')} title={t('mfa.title')}>
          <ScreenForm screen={screen} submit={t('continue')}>
            {withCode || screen.error ? (
              <TextField
                autoComplete="off"
                label={t('field.authorizationCode')}
                name="AuthorizationCode"
                required={false}
              />
            ) : null}
          </ScreenForm>
          {withCode || screen.error ? null : (
            <Switch onPress={() => setWithCode(true)}>{t('mfa.haveCode')}</Switch>
          )}
        </Step>
      );
    case 'mfa-confirm':
      return <MfaSetup screen={screen} />;
    case 'recovery-codes':
      return <RecoveryCodes codes={screen.recoveryCodes ?? []} next={screen.links.home} />;
    case 'logout':
      return (
        <Step description={t('logout.description')} title={t('logout.title')}>
          <ScreenForm screen={screen} submit={t('logout.submit')} />
        </Step>
      );
  }
}

function Step({
  children,
  description,
  title,
}: {
  children: ReactNode;
  description: string;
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

/** A native form post: the host owns the session, the antiforgery check and the redirect. */
function ScreenForm({
  children,
  screen,
  submit,
}: {
  children?: ReactNode;
  screen: LoginScreen;
  submit: string;
}) {
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);

  return (
    <form action={screen.action} className="grid gap-6" method="post" onSubmit={() => setPending(true)}>
      {Object.entries(screen.hidden).map(([name, value]) => (
        <input key={name} name={name} type="hidden" value={value} />
      ))}
      {screen.error ? (
        <InlineNote role="alert" tone="danger">
          {t(screen.kind === 'two-factor' ? 'error.code-not-accepted' : `error.${screen.error}`)}
        </InlineNote>
      ) : null}
      {children ? <div className="grid gap-5">{children}</div> : null}
      <Button aria-busy={pending} disabled={pending} type="submit" width="full">
        {submit}
      </Button>
    </form>
  );
}

function TextField({
  label,
  required = true,
  ...input
}: {
  autoComplete: string;
  inputMode?: 'numeric';
  label: string;
  name: string;
  required?: boolean;
}) {
  return (
    <Field>
      <Field.Label>{label}</Field.Label>
      <TextInput autoCapitalize="none" required={required} spellCheck={false} {...input} />
    </Field>
  );
}

function PasswordField({ autoComplete, label }: { autoComplete: string; label: string }) {
  return (
    <Field className="w-full">
      <Field.Label>{label}</Field.Label>
      <PasswordInput autoComplete={autoComplete} name="Password" required />
    </Field>
  );
}

const Quiet = ({ children }: { children: ReactNode }) => (
  <Typography className="text-content-secondary" variant="body-sm">
    {children}
  </Typography>
);

const TextLink = ({ children, href }: { children: ReactNode; href?: string }) => (
  <Typography as="div" variant="body-sm">
    <Link href={href}>{children}</Link>
  </Typography>
);

/** Another view of the same step, so a button with the look of the links around it. */
const Switch = ({ children, onPress }: { children: ReactNode; onPress: () => void }) => (
  <Typography as="div" variant="body-sm">
    <button className={linkVariants()} type="button" onClick={onPress}>
      {children}
    </button>
  </Typography>
);

function CopyButton({ text }: { text: string }) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState(false);

  return (
    <Button
      leadingIcon={copied ? 'check' : Copy}
      size="sm"
      variant="secondary"
      onClick={() => void navigator.clipboard.writeText(text).then(() => setCopied(true))}
    >
      {t(copied ? 'copied' : 'copy')}
    </Button>
  );
}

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

function MfaSetup({ screen }: { screen: LoginScreen }) {
  const { t } = useTranslation();
  const [scan, setScan] = useState(false);
  const { authenticatorUri, sharedKey } = screen;

  // After a wrong code IAM does not show the key again: the account is in the app already.
  if (!authenticatorUri || !sharedKey) {
    return (
      <Step description={t('code.description')} title={t('mfa.title')}>
        <ScreenForm screen={screen} submit={t('mfa.submit')}>
          <TextField autoComplete="one-time-code" inputMode="numeric" label={t('code.field')} name="Code" />
        </ScreenForm>
        <TextLink href={screen.action?.replace(/\/Confirm$/, '')}>{t('mfa.again')}</TextLink>
      </Step>
    );
  }

  return (
    <Step description={t('mfa.description')} title={t('mfa.title')}>
      <ScreenForm screen={screen} submit={t('mfa.submit')}>
        <ol className="m-0 grid list-none gap-8 p-0">
          <NumberedStep number={1} title={t('mfa.add')}>
            <Quiet>{t('mfa.apps')}</Quiet>
            {/* On a phone the app opens from the button: there is nothing to scan the code with. */}
            <div className="grid gap-2 sm:hidden">
              <Button
                leadingIcon={Smartphone}
                variant="secondary"
                width="full"
                onClick={() => location.assign(authenticatorUri)}
              >
                {t('mfa.open')}
              </Button>
              {scan ? null : <Switch onPress={() => setScan(true)}>{t('mfa.showQr')}</Switch>}
            </div>
            <div className="grid items-start gap-4 sm:grid-cols-[10rem_minmax(0,1fr)]">
              <div
                aria-label={t('mfa.qr')}
                className={`${scan ? '' : 'hidden '}size-40 rounded-control bg-white p-2 sm:block [&>svg]:block`}
                dangerouslySetInnerHTML={{ __html: renderSVG(authenticatorUri, { border: 0 }) }}
                role="img"
              />
              <div className="grid justify-items-start gap-2">
                <Quiet>{t('mfa.key')}</Quiet>
                <Typography
                  as="code"
                  className="max-w-40 text-content-primary [overflow-wrap:anywhere]"
                  data-testid="shared-key"
                  variant="code-md"
                >
                  {sharedKey.toUpperCase()}
                </Typography>
                <CopyButton text={sharedKey.replace(/\s/g, '').toUpperCase()} />
              </div>
            </div>
          </NumberedStep>
          <NumberedStep number={2} title={t('mfa.enter')}>
            <TextInput
              aria-label={t('code.field')}
              autoComplete="one-time-code"
              inputMode="numeric"
              name="Code"
              required
            />
          </NumberedStep>
        </ol>
      </ScreenForm>
    </Step>
  );
}

function download(name: string, text: string) {
  const link = Object.assign(document.createElement('a'), {
    download: name,
    href: `data:text/plain;charset=utf-8,${encodeURIComponent(text)}`,
  });
  link.click();
}

function RecoveryCodes({ codes, next }: { codes: readonly string[]; next: string }) {
  const { t } = useTranslation();
  const text = codes.join('\n');

  return (
    <Step description={t('codes.description')} title={t('codes.title')}>
      <div className="grid gap-5">
        <ul className="m-0 grid list-none grid-cols-2 gap-x-6 gap-y-0.5 p-0">
          {codes.map((code) => (
            <li key={code}>
              <Typography as="code" variant="code-md">
                {code}
              </Typography>
            </li>
          ))}
        </ul>
        <div className="flex gap-2">
          <CopyButton text={text} />
          <Button
            leadingIcon="download"
            size="sm"
            variant="secondary"
            onClick={() => download(`${t('codes.file')}.txt`, text)}
          >
            {t('codes.download')}
          </Button>
        </div>
      </div>
      <Button width="full" onClick={() => location.assign(next)}>
        {t('continue')}
      </Button>
    </Step>
  );
}

function passwordRules(
  { passwordRules: rules }: LoginScreen,
  t: TFunction,
  language: string,
): string {
  const required = (['uppercase', 'lowercase', 'digit', 'symbol'] as const).filter((rule) => rules?.[rule]);
  const list = [t('rule.length', { count: rules?.length ?? 0 }), ...required.map((rule) => t(`rule.${rule}`))];

  return t('reset.description', { rules: new Intl.ListFormat(language).format(list) });
}
