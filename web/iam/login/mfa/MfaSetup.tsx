import { TextInput } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import type { LoginScreen } from '../contract';
import { ScreenForm, TextField } from '../layout/ScreenForm';
import { Quiet, Step } from '../layout/Step';
import { TextLink } from '../layout/TextLink';
import { AddToApp } from './AddToApp';
import { NumberedStep } from './NumberedStep';

export function MfaSetup({ screen }: { screen: LoginScreen }) {
  const { t } = useTranslation();
  const { authenticatorUri, sharedKey } = screen;

  // After a wrong code IAM does not show the key again: the account is in the app already.
  if (!authenticatorUri || !sharedKey) {
    return <NextCode screen={screen} />;
  }

  return (
    <Step description={t('mfa.description')} title={t('mfa.title')}>
      <ScreenForm screen={screen} submit={t('mfa.submit')}>
        <ol className="m-0 grid list-none gap-8 p-0">
          <NumberedStep number={1} title={t('mfa.add')}>
            <Quiet>{t('mfa.apps')}</Quiet>
            <AddToApp sharedKey={sharedKey} uri={authenticatorUri} />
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

function NextCode({ screen }: { screen: LoginScreen }) {
  const { t } = useTranslation();

  return (
    <Step description={t('code.description')} title={t('mfa.title')}>
      <ScreenForm screen={screen} submit={t('mfa.submit')}>
        <TextField autoComplete="one-time-code" inputMode="numeric" label={t('code.field')} name="Code" />
      </ScreenForm>
      <TextLink href={screen.links.mfa}>{t('mfa.again')}</TextLink>
    </Step>
  );
}
