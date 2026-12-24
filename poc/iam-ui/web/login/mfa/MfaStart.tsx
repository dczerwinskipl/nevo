import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import type { LoginScreen } from '../contract';
import { ScreenForm, TextField } from '../layout/ScreenForm';
import { Step } from '../layout/Step';
import { SwitchView } from '../layout/TextLink';

export function MfaStart({ screen }: { screen: LoginScreen }) {
  const { t } = useTranslation();
  const [asked, setAsked] = useState(false);
  const withCode = asked || Boolean(screen.error);

  return (
    <Step description={t('mfa.start')} title={t('mfa.title')}>
      <ScreenForm screen={screen} submit={t('continue')}>
        {withCode ? (
          <TextField
            autoComplete="off"
            label={t('mfa.authorizationCode')}
            name="AuthorizationCode"
            required={false}
          />
        ) : null}
      </ScreenForm>
      {withCode ? null : <SwitchView onPress={() => setAsked(true)}>{t('mfa.haveCode')}</SwitchView>}
    </Step>
  );
}
