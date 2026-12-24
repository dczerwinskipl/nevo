import { AppNavigationFrame, AppShell, AppWorkspaceProvider, NavigationList, NavigationRow } from '@nevo/ui';
import { defaultNevoBrand } from '@nevo/ui/brand';
import { Link, Outlet, useRouterState } from '@tanstack/react-router';
import { AppWindow, ScrollText, Shield } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { ProductLogo } from '../../shared/ProductLogo';
import { PRODUCT } from '../shared/product';
import { ConsoleAccountMenu } from './ConsoleAccountMenu';
import { useNavigationFocus } from './useNavigationFocus';

const items = [
  { to: '/users', label: 'users', icon: 'users' },
  { to: '/applications', label: 'applications', icon: AppWindow },
  { to: '/roles', label: 'roles', icon: Shield },
  { to: '/events', label: 'events', icon: ScrollText },
] as const;

export function AdminLayout() {
  const { t } = useTranslation();

  return (
    <AppWorkspaceProvider>
      <AppShell
        brandPrimary={defaultNevoBrand.coreColor}
        labels={{
          closeNavigation: t('navigation.close'),
          navigationTitle: t('navigation.title'),
        }}
        navigation={<Navigation />}
      >
        <Outlet />
      </AppShell>
    </AppWorkspaceProvider>
  );
}

function Navigation() {
  const { t } = useTranslation();
  const pathname = useRouterState({ select: (state) => state.location.pathname });
  useNavigationFocus();

  return (
    <AppNavigationFrame
      brand={<ProductLogo name={PRODUCT} />}
      footer={<ConsoleAccountMenu />}
      label={t('navigation.product')}
    >
      <NavigationList>
        {items.map(({ icon, label, to }) => (
          <NavigationRow
            active={pathname === to || pathname.startsWith(`${to}/`)}
            icon={icon}
            key={to}
            label={t(label)}
            renderLink={(children, className) => (
              <Link className={className} to={to}>
                {children}
              </Link>
            )}
            selectionTreatment="surface"
          />
        ))}
      </NavigationList>
    </AppNavigationFrame>
  );
}
