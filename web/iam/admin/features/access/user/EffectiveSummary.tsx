import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { Act, Section } from '../../../shared/page/Section';
import { useCatalog } from '../../roles/read-model';

/** How much the user can do in the end, and the way to all of it. */
export function EffectiveSummary({ permissions, userId }: { permissions: string[]; userId: string }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const catalog = useCatalog();
  const allowed = [...new Set(permissions)];

  return (
    <Section
      action={
        allowed.length ? (
          <Act onClick={() => void navigate({ to: '/users/$userId/permissions', params: { userId } })}>
            {t('show')}
          </Act>
        ) : undefined
      }
      empty={
        allowed.length
          ? t('effectiveSummary', {
              count: allowed.length,
              applications: [...new Set(allowed.map(catalog.application).filter(Boolean))].join(', '),
            })
          : t('noAccess')
      }
      title={t('effectivePermissions')}
    >
      {null}
    </Section>
  );
}
