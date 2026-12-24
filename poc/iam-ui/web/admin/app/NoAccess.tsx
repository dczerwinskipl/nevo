import { Button, StandaloneScreen, StandaloneScreenHeader } from '@nevo/ui';
import { defaultNevoBrand } from '@nevo/ui/brand';
import { useTranslation } from 'react-i18next';

import { ProductLogo } from '../../shared/ProductLogo';
import { PRODUCT } from '../shared/product';
import { currentUserName, signOut } from '../shared/session';

/** Most people only sign in to their applications and have nothing to do here. */
export function NoAccess() {
  const { t } = useTranslation();

  return (
    <StandaloneScreen
      brand={(size) => <ProductLogo name={PRODUCT} size={size} />}
      brandPrimary={defaultNevoBrand.coreColor}
    >
      <div className="grid gap-6">
        <StandaloneScreenHeader
          description={t('noConsole.description', { name: currentUserName() })}
          title={t('noConsole.title')}
        />
        <Button variant="secondary" width="full" onClick={signOut}>
          {t('account.signOut')}
        </Button>
      </div>
    </StandaloneScreen>
  );
}
