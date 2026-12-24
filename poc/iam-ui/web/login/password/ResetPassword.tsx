import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';

import type { LoginScreen, PasswordRules } from '../contract';
import { PasswordField, ScreenForm } from '../layout/ScreenForm';
import { Step } from '../layout/Step';

export function ResetPassword({ screen }: { screen: LoginScreen }) {
  const { t, i18n } = useTranslation();

  return (
    <Step description={describe(screen.passwordRules, t, i18n.language)} title={t('reset.title')}>
      <ScreenForm screen={screen} submit={t('reset.submit')}>
        <PasswordField autoComplete="new-password" label={t('reset.password')} />
      </ScreenForm>
    </Step>
  );
}

function describe(rules: PasswordRules | undefined, t: TFunction, language: string): string {
  const required = (['uppercase', 'lowercase', 'digit', 'symbol'] as const).filter((rule) => rules?.[rule]);
  const list = [
    t('rule.length', { count: rules?.length ?? 0 }),
    ...required.map((rule) => t(`rule.${rule}`)),
  ];

  return t('reset.description', { rules: new Intl.ListFormat(language).format(list) });
}
