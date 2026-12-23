import { AppShell, AppWorkspaceProvider, NavigationRow } from '@nevo/ui';
import { Link, Outlet, useRouterState } from '@tanstack/react-router';
import { AppWindow, ScrollText, Shield } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { AccountMenu } from '../shared/from-specflow/AccountMenu';
import { defaultNevoBrand } from '../shared/from-specflow/NevoBrandLogo';
import { ProductNavigationFrame } from '../shared/from-specflow/ProductNavigationFrame';
import { useNavigationFocus } from '../shared/from-specflow/useNavigationFocus';
import { ProductLogo } from '../shared/ProductLogo';
import { PRODUCT } from './product';
import { currentUserName, signOut } from './session';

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
    <ProductNavigationFrame
      brand={<ProductLogo name={PRODUCT} />}
      footer={<AccountMenu userName={currentUserName()} onSignOut={signOut} />}
      label={t('navigation.product')}
    >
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
    </ProductNavigationFrame>
  );
}
