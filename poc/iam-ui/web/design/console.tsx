import {
  AppContent,
  AppContentContainer,
  AppShell,
  AppWorkspace,
  AppWorkspaceBody,
  AppWorkspaceProvider,
  Badge,
  BreadcrumbItem,
  Breadcrumbs,
  Button,
  Dialog,
  DialogBody,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
  Field,
  InformationList,
  InputGroup,
  Icon,
  NavigationRow,
  MenuItem,
  OverflowMenu,
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
  Tabs,
  TextInput,
  Typography,
  WorkspaceHeader,
  cn,
  useWorkspaceCapabilities,
  type IconGlyph,
  type StatusTone,
} from '@nevo/ui';
import {
  AppWindow,
  CalendarPlus,
  KeyRound,
  Lock,
  LogIn,
  Mail,
  Monitor,
  ScrollText,
  Shield,
  ShieldCheck,
  Smartphone,
  UserRound,
} from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { AccountMenu } from '../shared/from-specflow/AccountMenu';
import { defaultNevoBrand } from '../shared/from-specflow/NevoBrandLogo';
import { ProductNavigationFrame } from '../shared/from-specflow/ProductNavigationFrame';
import { ProductLogo } from '../shared/ProductLogo';
import { AccessTab, Removed, type AccessCase } from './access';
import { MicrosoftMark } from './login';
import { t } from './text';

type Status = 'active' | 'locked' | 'invited' | 'inactive';

export interface User {
  name: string;
  email: string;
  roles: string[];
  lastSignIn: string;
  mfa: boolean;
  status?: Status;
}

export const role = {
  accountant: t('Księgowość', 'Accounting'),
  reviewer: t('Akceptacja faktur', 'Invoice approval'),
  sales: t('Sprzedaż', 'Sales'),
  owner: t('Zarząd', 'Management'),
  admin: t('Administrator', 'Administrator'),
};

/** What the administrator needs to know, ahead of the API: see the notes for the fields it lacks. */
export const users: User[] = [
  { name: 'Adam Mazur', email: 'adam.mazur@nordwind.example', roles: [role.admin], lastSignIn: t('teraz', 'now'), mfa: true },
  { name: 'Anna Kowalczyk', email: 'anna.kowalczyk@nordwind.example', roles: [role.accountant], lastSignIn: t('12 min temu', '12 min ago'), mfa: true },
  { name: 'Jan Nowak', email: 'jan.nowak@nordwind.example', roles: [role.sales], lastSignIn: t('wczoraj', 'yesterday'), mfa: false },
  { name: 'Katarzyna Wojciechowska-Brzezińska', email: 'katarzyna.wojciechowska-brzezinska@ksiegowosc.nordwind.example', roles: [role.accountant, role.reviewer], lastSignIn: t('wczoraj', 'yesterday'), mfa: true, status: 'locked' },
  { name: 'Marek Lewandowski', email: 'marek.lewandowski@nordwind.example', roles: [role.owner, role.reviewer], lastSignIn: t('3 dni temu', '3 days ago'), mfa: true },
  { name: 'Olena Shevchenko', email: 'olena.shevchenko@nordwind.example', roles: [role.sales], lastSignIn: t('2 godz. temu', '2 hours ago'), mfa: true },
  { name: 'Piotr Zieliński', email: 'piotr.zielinski@nordwind.example', roles: [role.sales], lastSignIn: t('14 września', '14 September'), mfa: false, status: 'inactive' },
  { name: 'Sylwia Dąbrowska', email: 'sylwia.dabrowska@nordwind.example', roles: [role.accountant], lastSignIn: t('40 min temu', '40 min ago'), mfa: true },
  { name: 'Tomasz Woźniak', email: 'tomasz.wozniak@nordwind.example', roles: [role.sales], lastSignIn: t('nigdy', 'never'), mfa: false, status: 'invited' },
];

const statuses: Record<Status, { label: string; tone: StatusTone }> = {
  active: { label: t('Aktywne', 'Active'), tone: 'success' },
  locked: { label: t('Zablokowane', 'Locked'), tone: 'attention' },
  invited: { label: t('Zaproszone', 'Invited'), tone: 'info' },
  inactive: { label: t('Nieaktywne', 'Inactive'), tone: 'neutral' },
};

export function Shell({ children, page = 0 }: { children: ReactNode; page?: number }) {
  const { t: shared } = useTranslation();
  const items = [
    ['users', t('Użytkownicy', 'Users')],
    [AppWindow, t('Aplikacje', 'Applications')],
    [Shield, t('Role', 'Roles')],
    [ScrollText, t('Zdarzenia', 'Events')],
  ] as const;

  return (
    <AppWorkspaceProvider>
      <AppShell
        brandPrimary={defaultNevoBrand.coreColor}
        labels={{
          closeNavigation: shared('navigation.close'),
          navigationTitle: shared('navigation.title'),
        }}
        navigation={
          <ProductNavigationFrame
            brand={<ProductLogo name="nevo Identity" />}
            footer={<AccountMenu userName="Adam Mazur" onSignOut={() => undefined} />}
            label={shared('navigation.product')}
          >
            {items.map(([icon, label], index) => (
              <NavigationRow
                active={index === page}
                icon={icon}
                key={label}
                label={label}
                renderLink={(content, className) => (
                  <a className={className} href="#">
                    {content}
                  </a>
                )}
                selectionTreatment="surface"
              />
            ))}
          </ProductNavigationFrame>
        }
      >
        {children}
      </AppShell>
    </AppWorkspaceProvider>
  );
}

const tints = ['avatar-blue', 'avatar-teal', 'avatar-indigo'];

const avatarSizes = { xs: 'size-7 text-label-sm', sm: 'size-9 text-label-md', lg: 'size-16 text-title-lg' };

export function Avatar({ name, size = 'sm' }: { name: string; size?: keyof typeof avatarSizes }) {
  const words = name.split(/[ -]/);
  const initials = words[0]![0]! + words[1]![0]!;

  return (
    <span
      aria-hidden="true"
      className={cn(
        'flex shrink-0 items-center justify-center rounded-full',
        tints[(name.length + name.charCodeAt(0)) % tints.length],
        avatarSizes[size],
      )}
    >
      {initials}
    </span>
  );
}

/** Every task on a user starts from the list too, without opening the page first. */
function QuickActions({ user }: { user: User }) {
  return (
    <OverflowMenu
      label={user.name}
      size="sm"
      triggerLabel={t(`Działania: ${user.name}`, `Actions: ${user.name}`)}
    >
      {user.status === 'locked' ? <MenuItem>{t('Odblokuj', 'Unlock')}</MenuItem> : null}
      <MenuItem>{t('Zresetuj hasło', 'Reset password')}</MenuItem>
      <MenuItem>{t('Zresetuj MFA', 'Reset MFA')}</MenuItem>
      <MenuItem>{t('Dezaktywuj', 'Deactivate')}</MenuItem>
    </OverflowMenu>
  );
}

const count = (match: (user: User) => boolean) => users.filter(match).length;
/** Only people who sign in: an invitation or an inactive account has nothing to protect yet. */
const withoutMfa = (user: User) => !user.mfa && !user.status;
const filters = [
  ['all', t('Wszyscy', 'All'), users.length],
  ['locked', t('Zablokowani', 'Locked'), count((user) => user.status === 'locked')],
  ['mfa', t('Bez MFA', 'No MFA'), count(withoutMfa)],
  ['invited', t('Zaproszeni', 'Invited'), count((user) => user.status === 'invited')],
  ['inactive', t('Nieaktywni', 'Inactive'), count((user) => user.status === 'inactive')],
] as const;

const columns =
  '@min-[48rem]/users:grid-cols-[minmax(0,1fr)_9rem_8.5rem_5rem_7rem] @min-[48rem]/users:items-center';
const wideOnly = 'hidden @min-[48rem]/users:block';

function UserRow({ user }: { user: User }) {
  const status = statuses[user.status ?? 'active'];
  const [first, ...more] = user.roles;

  return (
    <InformationList.Item className="py-2.5" interactive>
      <InformationList.Content>
        <div className={cn('grid min-w-0 grid-cols-1 gap-x-5 gap-y-1.5', columns)}>
          <div className="flex min-w-0 items-center gap-3">
            <Avatar name={user.name} />
            <div className="grid min-w-0 flex-1 grid-cols-1 gap-0.5">
              <Typography as="h2" className="truncate" variant="title-sm">
                {user.name}
              </Typography>
              <Typography className="truncate text-content-secondary" variant="body-sm">
                {user.email}
              </Typography>
            </div>
          </div>
          <Typography as="div" className={cn('truncate', wideOnly)} variant="body-sm">
            {first}
            {more.length ? <span className="text-content-secondary"> +{more.length}</span> : null}
          </Typography>
          <Typography as="div" className={cn('text-content-secondary', wideOnly)} variant="body-sm">
            {user.lastSignIn}
          </Typography>
          <Typography as="div" className={cn('text-content-secondary', wideOnly)} variant="body-sm">
            {user.mfa ? (
              t('Włączone', 'On')
            ) : withoutMfa(user) ? (
              <span className="text-status-attention">{t('Brak', 'None')}</span>
            ) : (
              '–'
            )}
          </Typography>
          {/* The normal status is quiet text; narrow rows leave it out. */}
          {user.status ? (
            <Badge className="ml-12 @min-[48rem]/users:ml-0" tone={status.tone}>
              {status.label}
            </Badge>
          ) : (
            <Typography as="div" className={cn('text-content-secondary', wideOnly)} variant="body-sm">
              {status.label}
            </Typography>
          )}
        </div>
      </InformationList.Content>
      <InformationList.Trailing className="self-center">
        <QuickActions user={user} />
      </InformationList.Trailing>
    </InformationList.Item>
  );
}

function UserList() {
  return (
    <div className="@container/users grid min-w-0 grid-cols-1 gap-5">
      <div className="flex flex-col gap-3 @min-[48rem]/users:flex-row @min-[48rem]/users:items-center">
        <div className="w-full @min-[48rem]/users:max-w-90">
          <InputGroup>
            <InputGroup.Addon>
              <Icon name="search" size="sm" />
            </InputGroup.Addon>
            <TextInput
              aria-label={t('Szukaj użytkownika', 'Search users')}
              placeholder={t('Imię, nazwisko lub e-mail', 'Name or email')}
            />
          </InputGroup>
        </div>
        <div className="@min-[48rem]/users:w-48">
          <Select defaultValue="all">
            <SelectTrigger aria-label={t('Pokaż', 'Show')}>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {filters.map(([value, label, total]) => (
                <SelectItem key={value} value={value}>
                  {`${label} (${total})`}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
      </div>
      {/* Rows keep their hover inset, their text starts on the edge of the header and the search field. */}
      <div className="-mx-2 grid min-w-0 grid-cols-1 gap-1">
        <div className="flex gap-3 px-2 @max-[48rem]/users:hidden">
          <Typography
            as="div"
            className={cn('grid min-w-0 flex-1 gap-x-5 text-content-secondary', columns)}
            variant="label-sm"
          >
            <span>{t('Użytkownik', 'User')}</span>
            <span>{t('Rola', 'Role')}</span>
            <span>{t('Ostatnie logowanie', 'Last sign-in')}</span>
            <span>MFA</span>
            <span>{t('Konto', 'Account')}</span>
          </Typography>
          <span className="w-control-height-compact shrink-0" />
        </div>
        <InformationList>
          {users.map((user) => (
            <UserRow key={user.email} user={user} />
          ))}
        </InformationList>
      </div>
    </div>
  );
}

const listHeader = (
  <WorkspaceHeader
    actions={[
      {
        id: 'create',
        label: t('Dodaj użytkownika', 'Add user'),
        icon: 'plus',
        primary: true,
        onPress: () => undefined,
      },
    ]}
    icon="users"
    title={t('Użytkownicy', 'Users')}
  />
);

export function AccountsPage({ add = false }: { add?: boolean }) {
  return (
    <Shell>
      <AppWorkspace fit="bounded">
        <AppWorkspace.Primary header={listHeader}>
          <AppContent>
            <AppWorkspaceBody scroll="area">
              <AppContentContainer size="full">
                <UserList />
              </AppContentContainer>
            </AppWorkspaceBody>
          </AppContent>
        </AppWorkspace.Primary>
      </AppWorkspace>
      {add ? <AddUserDialog /> : null}
    </Shell>
  );
}

/** A new person is ready to work after one step: who they are and what they may do. */
function AddUserDialog() {
  return (
    <Dialog defaultOpen>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{t('Dodaj użytkownika', 'Add user')}</DialogTitle>
          <DialogDescription>
            {t(
              'Wyślemy zaproszenie z linkiem do ustawienia hasła.',
              'We will send an invitation with a link to set a password.',
            )}
          </DialogDescription>
        </DialogHeader>
        <DialogBody>
          <div className="grid gap-5">
            <Field>
              <Field.Label>{t('Imię i nazwisko', 'Full name')}</Field.Label>
              <TextInput defaultValue="Ewa Pawlak" />
            </Field>
            <Field>
              <Field.Label>{t('E-mail', 'Email')}</Field.Label>
              <TextInput defaultValue="ewa.pawlak@nordwind.example" type="email" />
            </Field>
            <div className="grid gap-5 sm:grid-cols-2">
              <Choice label={t('Rola', 'Role')} options={Object.values(role)} />
              <Choice label={t('Firma', 'Company')} options={companies} />
            </div>
          </div>
        </DialogBody>
        <DialogFooter>
          <Button variant="secondary">{t('Anuluj', 'Cancel')}</Button>
          <Button>{t('Wyślij zaproszenie', 'Send invitation')}</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

const companies = [t('Wszystkie firmy', 'All companies'), 'Nordwind Sp. z o.o.', 'Nordwind Logistics'];

function Choice({ label, options }: { label: string; options: string[] }) {
  return (
    <Field>
      <Field.Label>{label}</Field.Label>
      <Select defaultValue={options[0]}>
        <SelectTrigger>
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          {options.map((option) => (
            <SelectItem key={option} value={option}>
              {option}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
    </Field>
  );
}

export const act = (label: string, variant: 'secondary' | 'ghost' = 'secondary', icon?: 'plus') => (
  <Button
    // A borderless label ends on the edge of the bordered buttons above it.
    className={cn('shrink-0', variant === 'ghost' && '-mr-(--spacing-control-padding-compact)')}
    labelOverflow="nowrap"
    leadingIcon={icon}
    size="sm"
    variant={variant}
  >
    {label}
  </Button>
);

/** A part of a tab sits on the sheet itself: a heading and rows, no box inside the box. */
export function Section({
  action,
  children,
  title,
}: {
  action?: ReactNode;
  children: ReactNode;
  title: string;
}) {
  return (
    <section className="grid min-w-0 grid-cols-1 gap-2">
      <div className="flex min-h-control-height-compact items-center justify-between gap-4">
        <Typography as="h2" variant="title-md">
          {title}
        </Typography>
        {action}
      </div>
      <ul className="m-0 min-w-0 list-none divide-y divide-border-subtle p-0">{children}</ul>
    </section>
  );
}

/**
 * The one row of every tab, so the eye goes down the same three lines on all of them:
 * what it is, what is worth knowing about it, and what can be done or when it happened.
 */
export function Entry({
  action,
  attention = false,
  detail,
  fact = false,
  icon,
  note,
  title,
}: {
  action?: ReactNode;
  attention?: boolean;
  detail?: ReactNode;
  /** A label and its value: the value leads, the label is quiet. */
  fact?: boolean;
  icon: IconGlyph;
  note?: ReactNode;
  title: ReactNode;
}) {
  return (
    <li className="flex min-w-0 items-start gap-3 py-3.5">
      <span className={cn('flex h-[1lh] shrink-0 items-center text-title-sm', attention ? 'text-status-attention' : 'text-content-secondary')}>
        <Icon name={icon} size="md" />
      </span>
      <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-6 gap-y-1 @min-[44rem]/user:grid-cols-[14rem_minmax(0,1fr)]">
        <div className="grid min-w-0 gap-0.5">
          <Typography
            as="h3"
            className={cn(fact && 'text-content-secondary')}
            variant={fact ? 'body-md' : 'title-sm'}
          >
            {title}
          </Typography>
          {note ? (
            <Typography as="div" className="text-content-secondary" variant="body-sm">
              {note}
            </Typography>
          ) : null}
        </div>
        {detail ? (
          <Typography
            as="div"
            className={cn(
              'text-content-secondary [overflow-wrap:anywhere]',
              !fact && '@min-[44rem]/user:pt-0.5',
            )}
            variant={fact ? 'body-md' : 'body-sm'}
          >
            {detail}
          </Typography>
        ) : null}
      </div>
      {/* Centred on the title line, without making the row taller than one without an action. */}
      {action ? <div className="flex h-[1lh] shrink-0 items-center text-title-sm">{action}</div> : null}
    </li>
  );
}

export const value = (text: string) => <span className="text-content-primary">{text}</span>;
export const inCompanies = (names: string) => (
  <>
    {t('Firmy: ', 'Companies: ')}
    {value(names)}
  </>
);
export const when = (text: string) => (
  <Typography as="span" className="whitespace-nowrap text-content-secondary" variant="body-sm">
    {text}
  </Typography>
);
export const sections = 'grid min-w-0 grid-cols-1 gap-10';

function DetailsTab({ user }: { user: User }) {
  const locked = user.status === 'locked';

  return (
    <div className={sections}>
      <Section
        action={act(t('Wszystkie zdarzenia', 'All events'), 'ghost')}
        title={t('Ostatnia aktywność', 'Recent activity')}
      >
        {locked ? (
          <Entry
            action={when(t('dziś, 9:42', 'today, 9:42'))}
            attention
            detail={t('5 nieudanych prób logowania', '5 failed sign-in attempts')}
            icon={Lock}
            title={t('Konto zablokowane', 'Account locked')}
          />
        ) : null}
        <Entry
          action={when(locked ? t('wczoraj, 16:20', 'yesterday, 16:20') : t('dziś, 9:32', 'today, 9:32'))}
          detail={t('Faktury, Chrome na Windows', 'Invoices, Chrome on Windows')}
          icon={LogIn}
          title={t('Logowanie', 'Sign-in')}
        />
        <Entry
          action={when(t('14 grudnia', '14 December'))}
          detail={t(`${role.accountant}, Nordwind Logistics`, `${role.accountant}, Nordwind Logistics`)}
          icon={Shield}
          title={t('Przypisano rolę', 'Role assigned')}
        />
        <Entry action={when(t('2 grudnia', '2 December'))} icon={KeyRound} title={t('Zmieniono hasło', 'Password changed')} />
      </Section>
      <Section action={act(t('Edytuj', 'Edit'))} title={t('Dane użytkownika', 'User details')}>
        <Entry fact detail={value(user.email)} icon={Mail} title={t('E-mail', 'Email')} />
        <Entry fact detail={value(user.email.split('@')[0]!)} icon={UserRound} title={t('Nazwa użytkownika', 'Username')} />
        <Entry
          fact
          detail={value(t('3 marca 2026, Adam Mazur', '3 March 2026, Adam Mazur'))}
          icon={CalendarPlus}
          title={t('Dodano', 'Added')}
        />
      </Section>
    </div>
  );
}

function SignInTab() {
  return (
    <div className={sections}>
      <Section title={t('Metody logowania', 'Sign-in methods')}>
        <Entry
          action={act(t('Zresetuj', 'Reset'))}
          detail={t('Zmienione 2 grudnia', 'Changed 2 December')}
          icon={KeyRound}
          title={t('Hasło', 'Password')}
        />
        <Entry
          action={act(t('Zresetuj', 'Reset'))}
          detail={t('Aplikacja uwierzytelniająca, 8 kodów odzyskiwania', 'Authenticator app, 8 recovery codes')}
          icon={ShieldCheck}
          title="MFA"
        />
        <Entry
          action={act(t('Odłącz', 'Unlink'))}
          detail={t('Połączone 3 marca', 'Linked 3 March')}
          icon={MicrosoftMark}
          title={t('Konto Microsoft', 'Microsoft account')}
        />
      </Section>
      <Section
        action={act(t('Wyloguj wszystkie', 'Sign out all'))}
        title={t('Aktywne sesje', 'Active sessions')}
      >
        <Entry
          action={act(t('Wyloguj', 'Sign out'), 'ghost')}
          detail={t('Poznań, 18 godz. temu', 'Poznań, 18 hours ago')}
          icon={Monitor}
          title={t('Chrome na Windows', 'Chrome on Windows')}
        />
        <Entry
          action={act(t('Wyloguj', 'Sign out'), 'ghost')}
          detail={t('Poznań, 2 dni temu', 'Poznań, 2 days ago')}
          icon={Smartphone}
          title={t('Safari na iPhonie', 'Safari on iPhone')}
        />
      </Section>
    </div>
  );
}

/** What an action does is said here, when it is about to happen, not on the page. */
function ResetPasswordDialog() {
  return (
    <Dialog defaultOpen>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{t('Zresetować hasło?', 'Reset the password?')}</DialogTitle>
          <DialogDescription>
            {t(
              'Obecne hasło przestanie działać, sesje zostaną wylogowane, a konto odblokowane. Link do ustawienia nowego hasła wyślemy na adres:',
              'The current password stops working, sessions are signed out and the account is unlocked. We will send a link to set a new one to:',
            )}
          </DialogDescription>
        </DialogHeader>
        <DialogBody>
          <Typography className="[overflow-wrap:anywhere]" variant="body-md">
            {users[3]!.email}
          </Typography>
        </DialogBody>
        <DialogFooter>
          <Button variant="secondary">{t('Anuluj', 'Cancel')}</Button>
          <Button>{t('Zresetuj hasło', 'Reset password')}</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

type AccountTab = 'details' | 'access' | 'sign-in';

export function AccountPage({
  access = 'extra',
  active = false,
  dialog = false,
  removed = false,
  tab,
}: {
  access?: AccessCase;
  removed?: boolean;
  active?: boolean;
  dialog?: boolean;
  tab: AccountTab;
}) {
  return (
    <Shell>
      <AccountWorkspace access={access} tab={tab} user={users[active ? 1 : 3]!} />
      {dialog ? <ResetPasswordDialog /> : null}
      {removed ? <Removed /> : null}
    </Shell>
  );
}

function AccountWorkspace({ access, tab, user }: { access: AccessCase; tab: AccountTab; user: User }) {
  const { supportsSplit } = useWorkspaceCapabilities();
  const tabs = [
    ['details', t('Szczegóły', 'Details'), <DetailsTab key="details" user={user} />],
    ['access', t('Dostęp', 'Access'), <AccessTab access={access} key="access" />],
    ['sign-in', t('Poświadczenia', 'Credentials'), <SignInTab key="sign-in" />],
  ] as const;
  const status = statuses[user.status ?? 'active'];
  const page = t('Użytkownik', 'User');
  const none = () => undefined;
  const header = (
    <WorkspaceHeader
      actions={[
        { id: 'mfa', label: t('Zresetuj MFA', 'Reset MFA'), onPress: none },
        { id: 'copy', label: t('Kopiuj identyfikator', 'Copy ID'), onPress: none },
        { id: 'deactivate', label: t('Dezaktywuj', 'Deactivate'), onPress: none },
        { id: 'delete', label: t('Usuń użytkownika', 'Delete user'), tone: 'danger', onPress: none },
      ]}
      as="span"
      // Wide screens name the way back in the trail, stacked ones have the workspace's back button.
      identityContent={
        supportsSplit ? (
          <Breadcrumbs label={t('Położenie', 'Location')}>
            <BreadcrumbItem href="#">{t('Użytkownicy', 'Users')}</BreadcrumbItem>
            <BreadcrumbItem current>{user.name}</BreadcrumbItem>
          </Breadcrumbs>
        ) : undefined
      }
      title={page}
    />
  );

  return (
    <AppWorkspace fit="bounded">
      <AppWorkspace.Primary
        back={{ label: t('Powrót do: Użytkownicy', 'Back to Users'), onBack: none }}
        header={header}
      >
        <AppContent>
          <AppWorkspaceBody contentClassName="py-6" scroll="area">
            <AppContentContainer className="@container/user grid grid-cols-1 gap-6" size="full">
              {/* Who this is, what is wrong and the way to fix it, in one place above every tab. */}
              <div className="flex min-w-0 flex-wrap items-center justify-between gap-x-6 gap-y-4">
                <div className="flex min-w-0 items-center gap-4">
                  <Avatar name={user.name} size="lg" />
                  <div className="grid min-w-0 gap-1.5">
                    <Typography as="h1" className="[overflow-wrap:anywhere]" variant="title-lg">
                      {user.name}
                    </Typography>
                    <div className="flex flex-wrap items-center gap-x-2.5 gap-y-1.5">
                      <Badge tone={status.tone}>{status.label}</Badge>
                      <Typography as="div" className="text-content-secondary" variant="body-sm">
                        {user.status === 'locked'
                          ? t('do 9:57, po 5 nieudanych próbach', 'until 9:57, after 5 failed attempts')
                          : t(`Ostatnie logowanie: ${user.lastSignIn}`, `Last sign-in: ${user.lastSignIn}`)}
                      </Typography>
                    </div>
                  </div>
                </div>
                <div className="flex gap-2">
                  <Button variant="secondary">{t('Zresetuj hasło', 'Reset password')}</Button>
                  {user.status === 'locked' ? <Button>{t('Odblokuj', 'Unlock')}</Button> : null}
                </div>
              </div>
              <Tabs className="gap-5" defaultValue={tab}>
                {/* The first label starts on the line of the headings below it. */}
                <Tabs.List
                  aria-label={t('Użytkownik', 'User')}
                  className="mx-[calc(var(--app-body-padding-inline)*-1)] w-auto max-w-none px-[calc(var(--app-body-padding-inline)-var(--spacing-control-padding-default)-2px)]"
                >
                  {tabs.map(([value, label]) => (
                    <Tabs.Trigger key={value} value={value}>
                      {label}
                    </Tabs.Trigger>
                  ))}
                </Tabs.List>
                {tabs.map(([value, , content]) => (
                  <Tabs.Content key={value} value={value}>
                    {content}
                  </Tabs.Content>
                ))}
              </Tabs>
            </AppContentContainer>
          </AppWorkspaceBody>
        </AppContent>
      </AppWorkspace.Primary>
    </AppWorkspace>
  );
}
