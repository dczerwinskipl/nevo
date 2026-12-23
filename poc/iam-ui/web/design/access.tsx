import {
  Icon,
  MenuItem,
  OverflowMenu,
  Toast,
  ToastClose,
  ToastProvider,
  ToastTitle,
  ToastViewport,
  Typography,
} from '@nevo/ui';
import { CircleCheck, Shield } from 'lucide-react';

import { Entry, Section, act, inCompanies, role, sections } from './console';
import { AppTile, documents, invoices } from './tile';
import { t } from './text';

/** `roles`: everything comes from roles. `extra`: one permission given directly. `none`: a new user. */
export type AccessCase = 'roles' | 'extra' | 'none';

interface Allowed {
  name: string;
  companies: string;
  /** The roles it comes from; none means it was added to this user directly. */
  from: string[];
}

const main = 'Nordwind Sp. z o.o.';
const both = `${main}, Nordwind Logistics`;
const all = t('wszystkie', 'all');

const allowed = (extra: boolean): [application: string, items: Allowed[]][] => [
  [
    invoices,
    [
      { name: t('Przeglądanie faktur', 'View invoices'), companies: both, from: [role.accountant, role.reviewer] },
      { name: t('Wystawianie i poprawianie faktur', 'Create and edit invoices'), companies: both, from: [role.accountant] },
      { name: t('Akceptacja faktur', 'Approve invoices'), companies: main, from: [role.reviewer] },
    ],
  ],
  [
    documents,
    [
      { name: t('Przeglądanie dokumentów', 'View documents'), companies: both, from: [role.accountant] },
      ...(extra ? [{ name: t('Dodawanie dokumentów', 'Add documents'), companies: all, from: [] }] : []),
    ],
  ],
];

const menu = (name: string, items: string[]) => (
  <OverflowMenu label={name} size="sm" triggerLabel={t(`Działania: ${name}`, `Actions: ${name}`)}>
    {items.map((item) => (
      <MenuItem key={item}>{item}</MenuItem>
    ))}
  </OverflowMenu>
);

const Nothing = ({ children }: { children: string }) => (
  <Typography as="li" className="py-2 text-content-secondary" variant="body-sm">
    {children}
  </Typography>
);

export function AccessTab({ access }: { access: AccessCase }) {
  const none = access === 'none';

  return (
    <div className={sections}>
      <Section action={act(t('Przypisz rolę', 'Assign role'), 'secondary', 'plus')} title={t('Role', 'Roles')}>
        {none ? (
          <Nothing>{t('Brak przypisanych ról', 'No roles assigned')}</Nothing>
        ) : (
          [
            [role.accountant, both],
            [role.reviewer, main],
          ].map(([name, companies]) => (
            <Entry
              action={menu(name!, [t('Zmień firmy', 'Change companies'), t('Odbierz rolę', 'Remove role')])}
              detail={inCompanies(companies!)}
              icon={Shield}
              key={name}
              title={name}
            />
          ))
        )}
      </Section>
      <Section
        action={act(t('Dodaj', 'Add'), 'secondary', 'plus')}
        title={t('Efektywne uprawnienia', 'Effective permissions')}
      >
        {none ? (
          <Nothing>
            {t('Ten użytkownik nie ma dostępu do żadnej aplikacji', 'This user has no access to any application')}
          </Nothing>
        ) : (
          allowed(access === 'extra').map(([application, items]) => (
            <Application items={items} key={application} name={application} />
          ))
        )}
      </Section>
    </div>
  );
}

/** What the user can do in one application, for which companies and thanks to what. */
const Application = ({ items, name }: { items: Allowed[]; name: string }) => (
  <li className="grid grid-cols-1 gap-x-6 gap-y-3 py-4 @min-[44rem]/user:grid-cols-[14rem_minmax(0,1fr)]">
    <div className="flex items-center gap-3 self-start">
      <AppTile name={name} />
      <Typography as="h3" variant="title-sm">
        {name}
      </Typography>
    </div>
    <ul className="m-0 ml-12 grid min-w-0 list-none grid-cols-1 gap-4 p-0 @min-[44rem]/user:ml-0">
      {items.map(({ companies, from, name: permission }) => (
        <li className="flex min-w-0 items-start gap-3" key={permission}>
          <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-6 gap-y-0.5 @min-[44rem]/user:grid-cols-[minmax(0,1fr)_15rem]">
            <div className="grid min-w-0 gap-0.5">
              <Typography as="h4" variant="body-md">
                {permission}
              </Typography>
              <Typography as="div" className="text-content-secondary" variant="body-sm">
                {t('Firmy: ', 'Companies: ')}
                {companies}
              </Typography>
            </div>
            <Typography as="div" className="text-content-secondary @min-[44rem]/user:pt-0.5" variant="body-sm">
              {from.length
                ? `${from.length > 1 ? t('Role', 'Roles') : t('Rola', 'Role')}: ${from.join(', ')}`
                : t('Dodane bezpośrednio', 'Added directly')}
            </Typography>
          </div>
          <div className="flex h-[1lh] w-control-height-compact shrink-0 items-center text-title-sm">
            {from.length
              ? null
              : menu(permission, [t('Zmień firmy', 'Change companies'), t('Usuń uprawnienie', 'Remove permission')])}
          </div>
        </li>
      ))}
    </ul>
  </li>
);

/** The proposal for the shared Toast: one centred line, and the full width of a phone. */
export const Removed = () => (
  <ToastProvider label={t('Powiadomienie', 'Notification')}>
    <Toast className="flex-row items-center gap-3 py-2 pr-2" duration={600_000} type="background">
      <Icon className="shrink-0 text-status-success" name={CircleCheck} size="md" />
      <ToastTitle className="min-w-0 flex-1">
        {t('Usunięto uprawnienie: Dodawanie dokumentów', 'Permission removed: Add documents')}
      </ToastTitle>
      <span className="flex shrink-0 [&>button]:static">
        <ToastClose dismissLabel={t('Zamknij', 'Dismiss')} />
      </span>
    </Toast>
    <ToastViewport className="max-sm:max-w-none" />
  </ToastProvider>
);
