import { useTranslation } from 'react-i18next';

import { may, permissionFor, type Right } from './rights';

/** Names the permissions without which something is not on the page, so nobody takes "not visible" for "none". */
export function useMissing() {
  const { t, i18n } = useTranslation();

  return (
    key: 'missing.here' | 'missing.some' | 'missing.change',
    ...rights: Right[]
  ): string | undefined => {
    const missing = rights.filter((right) => !may(right));
    const permissions = missing.map((right) => t(`permission.${permissionFor(right).replace(/\./g, '_')}`));

    return missing.length
      ? t(key, {
          count: missing.length,
          permissions: new Intl.ListFormat(i18n.language).format(permissions),
        })
      : undefined;
  };
}
