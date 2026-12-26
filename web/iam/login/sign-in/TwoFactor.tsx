import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import type { LoginScreen } from '../contract';
import { ScreenForm, TextField } from '../layout/ScreenForm';
import { Quiet, Step } from '../layout/Step';
import { SwitchView } from '../layout/TextLink';

/** IAM takes both kinds of code in one field; the user sees one of them at a time. */
export function TwoFactor({ screen }: { screen: LoginScreen }) {
  const { t } = useTranslation();
  const [recovery, setRecovery] = useState(false);
  const kind = recovery ? 'recovery' : 'code';

  return (
    <Step description={t(`${kind}.description`)} title={t(`${kind}.title`)}>
      <ScreenForm key={kind} error={t('error.code-not-accepted')} screen={screen} submit={t('continue')}>
        <TextField
          autoComplete={recovery ? 'off' : 'one-time-code'}
          inputMode={recovery ? undefined : 'numeric'}
          label={t(`${kind}.field`)}
          name="Code"
        />
      </ScreenForm>
      <div className="grid gap-2">
        {recovery ? <Quiet>{t('recovery.none')}</Quiet> : null}
        <SwitchView onPress={() => setRecovery(!recovery)}>{t(`${kind}.other`)}</SwitchView>
      </div>
    </Step>
  );
}
