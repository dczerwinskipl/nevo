import { Button, TextInput, Typography } from '@nevo/ui';
import { Smartphone } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { renderSVG } from 'uqr';

import type { LoginScreen } from '../contract';
import { ScreenForm, TextField } from '../layout/ScreenForm';
import { Quiet, Step } from '../layout/Step';
import { SwitchView, TextLink } from '../layout/TextLink';
import { CopyButton } from './CopyButton';

export function MfaSetup({ screen }: { screen: LoginScreen }) {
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
              {scan ? null : <SwitchView onPress={() => setScan(true)}>{t('mfa.showQr')}</SwitchView>}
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
