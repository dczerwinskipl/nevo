import { Button } from '@nevo/ui';
import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';

import type { LoginScreen, PasswordRules } from '../contract';
import { PasswordField, ScreenForm } from '../layout/ScreenForm';
import { Step } from '../layout/Step';
import { TextLink } from '../layout/TextLink';

export function ResetPassword({ screen }: { screen: LoginScreen }) {
  const { t, i18n } = useTranslation();
  if (screen.error === 'reset-link-invalid') {
    return (
      <Step description={t('expired.description')} title={t('expired.title')}>
        <Button width="full" onClick={() => location.assign(screen.links.forgotPassword)}>
          {t('expired.submit')}
        </Button>
        <TextLink href={screen.links.login}>{t('back')}</TextLink>
      </Step>
    );
  }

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
