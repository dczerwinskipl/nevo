import {
  AppContent,
  AppContentContainer,
  AppWorkspace,
  AppWorkspaceBody,
  Badge,
  BreadcrumbItem,
  Breadcrumbs,
  Button,
  CheckboxField,
  Icon,
  InformationList,
  InputGroup,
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
} from '@nevo/ui';
import {
  AppWindow,
  Copy,
  KeyRound,
  Lock,
  LogIn,
  Mail,
  ScrollText,
  Shield,
  ShieldAlert,
  ShieldCheck,
  ShieldOff,
  UserPlus,
} from 'lucide-react';
import { Fragment, type ReactNode } from 'react';

import { Avatar, Section, Shell, act, role, sections, users, value } from './console';
import { AppTile, documents, invoices, reports } from './tile';
import { t } from './text';

const none = () => undefined;
const [adam, anna, jan, katarzyna, marek, olena, , sylwia, tomasz] = users.map(({ name }) => name) as string[];

/* ---------- The frame of a list and of the page behind one row ---------- */

function ListPage({
  add,
  children,
  icon,
  page,
  title,
}: {
  add?: string;
  children: ReactNode;
  icon: IconGlyph;
  page: number;
  title: string;
}) {
  return (
    <Shell page={page}>
      <AppWorkspace fit="bounded">
        <AppWorkspace.Primary
          header={
            <WorkspaceHeader
              actions={add ? [{ id: 'add', label: add, icon: 'plus', primary: true, onPress: none }] : undefined}
              icon={icon}
              title={title}
            />
          }
        >
          <AppContent>
            <AppWorkspaceBody scroll="area">
              <AppContentContainer className="@container/list grid grid-cols-1 gap-5" size="full">
                {children}
              </AppContentContainer>
            </AppWorkspaceBody>
          </AppContent>
        </AppWorkspace.Primary>
      </AppWorkspace>
    </Shell>
  );
}

interface DetailProps {
  action?: ReactNode;
  children: ReactNode;
  lead?: ReactNode;
  menu: string[];
  name: string;
  page: number;
  parent: string;
  title: string;
  summary: ReactNode;
}

const DetailPage = (props: DetailProps) => (
  <Shell page={props.page}>
    <Detail {...props} />
  </Shell>
);

function Detail({ action, children, lead, menu, name, parent, summary, title }: DetailProps) {
  const { supportsSplit } = useWorkspaceCapabilities();

  return (
    <AppWorkspace fit="bounded">
      <AppWorkspace.Primary
        back={{ label: t(`Powrót do: ${parent}`, `Back to ${parent}`), onBack: none }}
        header={
          <WorkspaceHeader
            actions={menu.map((label, index) => ({
              id: label,
              label,
              onPress: none,
              tone: index === menu.length - 1 ? ('danger' as const) : undefined,
            }))}
            as="span"
            identityContent={
              supportsSplit ? (
                <Breadcrumbs label={t('Położenie', 'Location')}>
                  <BreadcrumbItem href="#">{parent}</BreadcrumbItem>
                  <BreadcrumbItem current>{name}</BreadcrumbItem>
                </Breadcrumbs>
              ) : undefined
            }
            title={title}
          />
        }
      >
        <AppContent>
          <AppWorkspaceBody contentClassName="py-6" scroll="area">
            <AppContentContainer className="@container/user grid grid-cols-1 gap-6" size="full">
              <div className="flex min-w-0 flex-wrap items-center justify-between gap-x-6 gap-y-4">
                <div className="flex min-w-0 items-center gap-4">
                  {lead}
                  <div className="grid min-w-0 gap-1.5">
                    <Typography as="h1" className="[overflow-wrap:anywhere]" variant="title-lg">
                      {name}
                    </Typography>
                    <Typography as="div" className="text-content-secondary" variant="body-sm">
                      {summary}
                    </Typography>
                  </div>
                </div>
                {action}
              </div>
              {children}
            </AppContentContainer>
          </AppWorkspaceBody>
        </AppContent>
      </AppWorkspace.Primary>
    </AppWorkspace>
  );
}

/* ---------- One list for users, roles and applications ---------- */

function List({ children, columns, heads }: { children: ReactNode; columns: string; heads: string[] }) {
  return (
    <div className="-mx-2 grid min-w-0 grid-cols-1 gap-1">
      <div className="flex gap-3 px-2 @max-[48rem]/list:hidden">
        <Typography
          as="div"
          className={cn('grid min-w-0 flex-1 gap-x-5 text-content-secondary', columns)}
          variant="label-sm"
        >
          {heads.map((head) => (
            <span key={head}>{head}</span>
          ))}
        </Typography>
        <span className="w-control-height-compact shrink-0" />
      </div>
      <InformationList>{children}</InformationList>
    </div>
  );
}

function Row({
  cells,
  columns,
  lead,
  menu,
  sub,
  title,
}: {
  /** The first one stays on narrow screens, under the title. */
  cells: ReactNode[];
  columns: string;
  lead?: ReactNode;
  menu: string[];
  sub: string;
  title: string;
}) {
  return (
    <InformationList.Item className="py-2.5" interactive>
      <InformationList.Content>
        <div className={cn('grid min-w-0 grid-cols-1 gap-x-5 gap-y-2', columns)}>
          <div className="flex min-w-0 items-center gap-3">
            {lead}
            <div className="grid min-w-0 flex-1 grid-cols-1 gap-0.5">
              <Typography as="h2" className="truncate" variant="title-sm">
                {title}
              </Typography>
              <Typography className="text-content-secondary @min-[48rem]/list:truncate" variant="body-sm">
                {sub}
              </Typography>
            </div>
          </div>
          {cells.map((cell, index) => (
            <Typography
              as="div"
              className={cn(
                'text-content-secondary',
                index > 0 && 'hidden @min-[48rem]/list:block',
                index === 0 && lead && 'ml-12 @min-[48rem]/list:ml-0',
              )}
              key={index}
              variant="body-sm"
            >
              {cell}
            </Typography>
          ))}
        </div>
      </InformationList.Content>
      <InformationList.Trailing className="self-center">
        <OverflowMenu label={title} size="sm" triggerLabel={t(`Działania: ${title}`, `Actions: ${title}`)}>
          {menu.map((item) => (
            <MenuItem key={item}>{item}</MenuItem>
          ))}
        </OverflowMenu>
      </InformationList.Trailing>
    </InformationList.Item>
  );
}

const people = (count: number) =>
  t(
    count === 1 ? '1 osoba' : count < 5 ? `${count} osoby` : `${count} osób`,
    count === 1 ? '1 person' : `${count} people`,
  );

/** Who has it: faces first, the number after them. */
function Faces({ names }: { names: string[] }) {
  return (
    <span className="flex items-center gap-2.5">
      <span className="flex gap-1">
        {names.slice(0, 3).map((name) => (
          <Avatar key={name} name={name} size="xs" />
        ))}
      </span>
      {people(names.length)}
    </span>
  );
}

/* ---------- Roles ---------- */


const roles = [
  {
    name: role.accountant,
    does: t('Wystawia i poprawia faktury', 'Creates and edits invoices'),
    where: `${invoices}, ${documents}`,
    who: [anna!, katarzyna!, sylwia!],
  },
  {
    name: role.reviewer,
    does: t('Zatwierdza i odrzuca faktury', 'Approves and rejects invoices'),
    where: invoices,
    who: [marek!, katarzyna!],
  },
  {
    name: role.sales,
    does: t('Przegląda faktury swoich klientów', 'Views invoices of own customers'),
    where: invoices,
    who: [jan!, olena!, tomasz!, 'Piotr Zieliński'],
  },
  {
    name: role.owner,
    does: t('Przegląda wszystko i pobiera raporty', 'Views everything and downloads reports'),
    where: t('Wszystkie', 'All'),
    who: [marek!],
  },
  {
    name: role.admin,
    does: t('Zarządza użytkownikami, rolami i aplikacjami', 'Manages users, roles and applications'),
    where: 'nevo Identity',
    who: [adam!],
  },
];

const roleColumns =
  '@min-[48rem]/list:grid-cols-[minmax(0,1fr)_10rem_11rem] @min-[48rem]/list:items-center';

export const RolesPage = () => (
  <ListPage add={t('Utwórz rolę', 'Create role')} icon={Shield} page={2} title={t('Role', 'Roles')}>
    <List
      columns={roleColumns}
      heads={[t('Rola', 'Role'), t('Użytkownicy', 'Users'), t('Aplikacje', 'Applications')]}
    >
      {roles.map(({ does, name, where, who }) => (
        <Row
          cells={[<Faces key="who" names={who} />, where]}
          columns={roleColumns}
          key={name}
          menu={[t('Przypisz użytkownikowi', 'Assign to a user'), t('Duplikuj', 'Duplicate'), t('Usuń', 'Delete')]}
          sub={does}
          title={name}
        />
      ))}
    </List>
  </ListPage>
);

const permissions: [application: string, items: [name: string, allowed: boolean][]][] = [
  [
    invoices,
    [
      [t('Przeglądanie faktur', 'View invoices'), true],
      [t('Wystawianie i poprawianie faktur', 'Create and edit invoices'), true],
      [t('Akceptacja faktur', 'Approve invoices'), false],
      [t('Usuwanie faktur', 'Delete invoices'), false],
    ],
  ],
  [
    documents,
    [
      [t('Przeglądanie dokumentów', 'View documents'), true],
      [t('Dodawanie dokumentów', 'Add documents'), false],
    ],
  ],
  [reports, [[t('Pobieranie raportów', 'Download reports'), false]]],
];

export function RolePage({ changed = false, tab }: { changed?: boolean; tab: 'permissions' | 'users' }) {
  const { does, name, who } = roles[0]!;

  return (
    <DetailPage
      menu={[t('Edytuj nazwę i opis', 'Edit name and description'), t('Duplikuj', 'Duplicate'), t('Usuń rolę', 'Delete role')]}
      name={name}
      page={2}
      parent={t('Role', 'Roles')}
      summary={does}
      title={t('Rola', 'Role')}
    >
      <Tabs className="gap-5" defaultValue={tab}>
        <Tabs.List
          aria-label={t('Rola', 'Role')}
          className="mx-[calc(var(--app-body-padding-inline)*-1)] w-auto max-w-none px-[calc(var(--app-body-padding-inline)-var(--spacing-control-padding-default)-2px)]"
        >
          <Tabs.Trigger value="permissions">{t('Uprawnienia', 'Permissions')}</Tabs.Trigger>
          <Tabs.Trigger value="users">{t('Użytkownicy', 'Users')}</Tabs.Trigger>
        </Tabs.List>
        <Tabs.Content value="permissions">
          <Permissions changed={changed} users={who.length} />
        </Tabs.Content>
        <Tabs.Content value="users">
          <Section
            action={act(t('Przypisz użytkownikowi', 'Assign to a user'), 'secondary', 'plus')}
            title={people(who.length)}
          >
            {who.map((person, index) => (
              <li className="flex min-w-0 items-center gap-3 py-3" key={person}>
                <Avatar name={person} />
                <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-6 gap-y-0.5 @min-[44rem]/user:grid-cols-[17rem_minmax(0,1fr)] @min-[44rem]/user:items-center">
                  <Typography as="h3" className="[overflow-wrap:anywhere]" variant="title-sm">
                    {person}
                  </Typography>
                  <Typography as="div" className="text-content-secondary" variant="body-sm">
                    {t('Firmy: ', 'Companies: ')}
                    {value(index ? 'Nordwind Sp. z o.o.' : 'Nordwind Sp. z o.o., Nordwind Logistics')}
                  </Typography>
                </div>
                <OverflowMenu label={person} size="sm" triggerLabel={t(`Działania: ${person}`, `Actions: ${person}`)}>
                  <MenuItem>{t('Zmień firmy', 'Change companies')}</MenuItem>
                  <MenuItem>{t('Odbierz rolę', 'Remove role')}</MenuItem>
                </OverflowMenu>
              </li>
            ))}
          </Section>
        </Tabs.Content>
      </Tabs>
    </DetailPage>
  );
}

/** What the role allows and what it does not, application by application. Saving appears with the first change. */
function Permissions({ changed, users: affected }: { changed: boolean; users: number }) {
  return (
    <div className="grid grid-cols-1 gap-2">
      <div className="divide-y divide-border-subtle">
        {permissions.map(([application, items], group) => (
          <section
            className="grid grid-cols-1 gap-x-6 gap-y-3 py-5 first:pt-1 @min-[44rem]/user:grid-cols-[14rem_minmax(0,1fr)]"
            key={application}
          >
            <div className="flex items-start gap-3">
              <AppTile name={application} />
              <div className="grid gap-0.5">
                <Typography as="h2" variant="title-sm">
                  {application}
                </Typography>
                <Typography as="div" className="text-content-secondary" variant="body-sm">
                  {t(
                    `${items.filter(([, allowed]) => allowed).length + (changed && group === 0 ? 1 : 0)} z ${items.length}`,
                    `${items.filter(([, allowed]) => allowed).length + (changed && group === 0 ? 1 : 0)} of ${items.length}`,
                  )}
                </Typography>
              </div>
            </div>
            <div className="ml-12 grid gap-3 @min-[44rem]/user:ml-0">
              {items.map(([label, allowed], index) => (
                <CheckboxField
                  className="mt-0"
                  defaultChecked={allowed || (changed && group === 0 && index === 2)}
                  fieldClassName="items-center"
                  key={label}
                  label={label}
                />
              ))}
            </div>
          </section>
        ))}
      </div>
      {changed ? (
        <div className="flex flex-wrap items-center justify-between gap-3 border-t border-border-subtle pt-4">
          <Typography as="div" className="text-content-secondary" variant="body-sm">
            {t(`Zmiana obejmie ${people(affected)}`, `This changes the access of ${people(affected)}`)}
          </Typography>
          <div className="flex gap-2">
            <Button variant="secondary">{t('Anuluj', 'Cancel')}</Button>
            <Button>{t('Zapisz zmiany', 'Save changes')}</Button>
          </div>
        </div>
      ) : null}
    </div>
  );
}

/* ---------- Applications ---------- */

const web = t('Aplikacja webowa', 'Web application');
const applications = [
  { name: invoices, host: 'faktury.nordwind.example', kind: web, used: t('2 min temu', '2 min ago') },
  { name: documents, host: 'dokumenty.nordwind.example', kind: web, used: t('40 min temu', '40 min ago') },
  { name: reports, host: 'raporty.nordwind.example', kind: web, used: t('wczoraj', 'yesterday') },
  {
    name: t('Integracja z ERP', 'ERP integration'),
    host: t('Łączy się bez użytkownika', 'Connects without a user'),
    kind: t('Usługa', 'Service'),
    used: t('5 min temu', '5 min ago'),
  },
  { name: 'nevo Identity', host: 'identity.nordwind.example', kind: web, used: t('teraz', 'now') },
];
const applicationColumns =
  '@min-[48rem]/list:grid-cols-[minmax(0,1fr)_10rem_11rem] @min-[48rem]/list:items-center';

export const ApplicationsPage = () => (
  <ListPage
    add={t('Dodaj aplikację', 'Add application')}
    icon={AppWindow}
    page={1}
    title={t('Aplikacje', 'Applications')}
  >
    <List
      columns={applicationColumns}
      heads={[t('Aplikacja', 'Application'), t('Rodzaj', 'Type'), t('Ostatnio używana', 'Last used')]}
    >
      {applications.map(({ host, kind, name, used }) => (
        <Row
          cells={[<span className="@max-[48rem]/list:hidden" key="kind">{kind}</span>, used]}
          columns={applicationColumns}
          key={name}
          lead={<AppTile name={name} />}
          menu={[t('Kopiuj identyfikator klienta', 'Copy client ID'), t('Usuń', 'Delete')]}
          sub={host}
          title={name}
        />
      ))}
    </List>
  </ListPage>
);

const copy = (
  <Button className="shrink-0" labelOverflow="nowrap" leadingIcon={Copy} size="sm" variant="secondary">
    {t('Kopiuj', 'Copy')}
  </Button>
);

/** An address wraps after a dot or a slash, never inside a word. */
const Address = ({ children }: { children: string }) =>
  children.split(/(?<=[./])(?=[^./])/).map((part, index) => (
    <Fragment key={index}>
      {index ? <wbr /> : null}
      {part}
    </Fragment>
  ));

/** One value a developer needs: label, value, copy. */
function Setting({ action, children, label }: { action?: ReactNode; children: ReactNode; label: string }) {
  return (
    <li className="flex min-h-14 min-w-0 items-center gap-3 py-3">
      <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-6 gap-y-1 @min-[44rem]/user:grid-cols-[14rem_minmax(0,1fr)]">
        <Typography as="h3" className="text-content-secondary" variant="body-md">
          {label}
        </Typography>
        <Typography as="div" className="[overflow-wrap:anywhere]" variant="body-md">
          {children}
        </Typography>
      </div>
      {action}
    </li>
  );
}

export function ApplicationPage() {
  const { name } = applications[0]!;

  return (
    <DetailPage
      action={<Button variant="secondary">{t('Edytuj', 'Edit')}</Button>}
      lead={<AppTile name={name} size="lg" />}
      menu={[t('Wygeneruj nowy klucz tajny', 'Generate a new secret'), t('Usuń aplikację', 'Delete application')]}
      name={name}
      page={1}
      parent={t('Aplikacje', 'Applications')}
      summary={web}
      title={t('Aplikacja', 'Application')}
    >
      <div className={cn(sections, 'pt-2')}>
        <Section title={t('Konfiguracja', 'Configuration')}>
          <Setting action={copy} label={t('Adres serwera IAM', 'IAM server address')}>
            <Address>https://login.nordwind.example</Address>
          </Setting>
          <Setting action={copy} label={t('Identyfikator klienta', 'Client ID')}>
            nordwind-invoices
          </Setting>
          <Setting action={act(t('Wygeneruj nowy', 'Generate new'))} label={t('Klucz tajny klienta', 'Client secret')}>
            {t('Utworzony 3 marca', 'Created 3 March')}
          </Setting>
        </Section>
        <Section title={t('Adresy przekierowania', 'Redirect addresses')}>
          <Setting label={t('Po zalogowaniu', 'After sign-in')}>
            <div>
              <Address>https://faktury.nordwind.example/callback</Address>
            </div>
            <div>
              <Address>https://test.faktury.nordwind.example/callback</Address>
            </div>
          </Setting>
          <Setting label={t('Po wylogowaniu', 'After sign-out')}>
            <Address>https://faktury.nordwind.example</Address>
          </Setting>
        </Section>
        <Section title={t('Role z dostępem', 'Roles with access')}>
          {roles.slice(0, 3).map((item) => (
            <li className="flex min-h-14 min-w-0 items-center gap-3 py-3" key={item.name}>
              <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-6 gap-y-0.5 @min-[44rem]/user:grid-cols-[14rem_minmax(0,1fr)] @min-[44rem]/user:items-center">
                <Typography as="h3" variant="title-sm">
                  {item.name}
                </Typography>
                <Typography as="div" className="text-content-secondary" variant="body-sm">
                  {item.does}
                </Typography>
              </div>
              <Typography as="div" className="shrink-0 text-content-secondary" variant="body-sm">
                <Faces names={item.who} />
              </Typography>
            </li>
          ))}
        </Section>
      </div>
    </DetailPage>
  );
}

/* ---------- Events ---------- */

interface Happening {
  who: string;
  what: string;
  detail: string;
  time: string;
  icon: IconGlyph;
  /** Routine is quiet, a change is said clearly, a problem has the colour. */
  weight?: 'routine' | 'problem';
}

const days: [string, Happening[]][] = [
  [
    t('Dzisiaj', 'Today'),
    [
      { who: anna!, what: t('Logowanie', 'Signed in'), detail: invoices, time: '9:52', icon: LogIn, weight: 'routine' },
      { who: katarzyna!, what: t('Konto zablokowane', 'Account locked'), detail: t('5 nieudanych prób logowania od 9:38', '5 failed sign-in attempts since 9:38'), time: '9:42', icon: Lock, weight: 'problem' },
      { who: sylwia!, what: t('Logowanie', 'Signed in'), detail: documents, time: '9:24', icon: LogIn, weight: 'routine' },
      { who: tomasz!, what: t('Dodano użytkownika', 'User added'), detail: t('Rola: Sprzedaż. Przez: Adam Mazur', 'Role: Sales. By: Adam Mazur'), time: '9:10', icon: UserPlus },
      { who: adam!, what: t('Logowanie', 'Signed in'), detail: 'nevo Identity', time: '9:02', icon: LogIn, weight: 'routine' },
    ],
  ],
  [
    t('Wczoraj', 'Yesterday'),
    [
      { who: marek!, what: t('Przypisano rolę', 'Role assigned'), detail: t(`${role.reviewer}, Nordwind Logistics. Przez: Adam Mazur`, `${role.reviewer}, Nordwind Logistics. By: Adam Mazur`), time: '16:31', icon: Shield },
      { who: jan!, what: t('Nieudane logowanie', 'Failed sign-in'), detail: t('Błędne hasło, 2 razy', 'Wrong password, twice'), time: '15:07', icon: ShieldAlert, weight: 'problem' },
      { who: olena!, what: t('Włączono MFA', 'MFA turned on'), detail: t('Aplikacja uwierzytelniająca', 'Authenticator app'), time: '11:48', icon: ShieldCheck },
      { who: anna!, what: t('Zmieniono hasło', 'Password changed'), detail: '', time: '10:15', icon: KeyRound },
      { who: 'Piotr Zieliński', what: t('Dezaktywowano konto', 'Account deactivated'), detail: t('Przez: Adam Mazur', 'By: Adam Mazur'), time: '8:40', icon: ShieldOff },
      { who: 'Piotr Zieliński', what: t('Wysłano link do zmiany hasła', 'Password reset link sent'), detail: '', time: '8:12', icon: Mail, weight: 'routine' },
    ],
  ],
];

const Filter = ({ label, options }: { label: string; options: string[] }) => (
  <Select defaultValue={options[0]}>
    <SelectTrigger aria-label={label}>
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
);

export const EventsPage = () => (
  <ListPage icon={ScrollText} page={3} title={t('Zdarzenia', 'Events')}>
    <div className="grid grid-cols-1 gap-3 @min-[20rem]/list:grid-cols-2 @min-[48rem]/list:grid-cols-[minmax(0,22.5rem)_12rem_10rem]">
      <div className="@min-[20rem]/list:col-span-2 @min-[48rem]/list:col-span-1">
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
      <Filter
        label={t('Rodzaj', 'Type')}
        options={[
          t('Wszystkie zdarzenia', 'All events'),
          t('Problemy', 'Problems'),
          t('Logowania', 'Sign-ins'),
          t('Hasła i MFA', 'Passwords and MFA'),
          t('Zmiany dostępu', 'Access changes'),
        ]}
      />
      <Filter
        label={t('Okres', 'Period')}
        options={[t('Ostatnie 7 dni', 'Last 7 days'), t('Ostatnie 30 dni', 'Last 30 days')]}
      />
    </div>
    <div className="grid grid-cols-1 gap-7">
      {days.map(([day, items]) => (
        <section className="grid grid-cols-1 gap-1" key={day}>
          <Typography as="h2" variant="title-md">
            {day}
          </Typography>
          <ul className="m-0 list-none divide-y divide-border-subtle p-0">
            {items.map((item) => (
              <HappeningRow item={item} key={item.time} />
            ))}
          </ul>
        </section>
      ))}
    </div>
  </ListPage>
);

function HappeningRow({ item: { detail, icon, time, weight, what, who } }: { item: Happening }) {
  const routine = weight === 'routine';

  return (
    <li className="flex min-w-0 items-center gap-3 py-2.5">
      <Avatar name={who} />
      <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-5 gap-y-0.5 @min-[48rem]/list:grid-cols-[17rem_minmax(0,1fr)] @min-[48rem]/list:items-center">
        <Typography as="h3" className="@min-[48rem]/list:truncate" variant={routine ? 'body-md' : 'title-sm'}>
          {who}
        </Typography>
        <div className="flex min-w-0 items-start gap-2.5">
          <span
            className={cn(
              'flex h-[1lh] shrink-0 items-center text-body-md',
              weight === 'problem' ? 'text-status-attention' : 'text-content-secondary',
            )}
          >
            <Icon name={icon} size="sm" />
          </span>
          <div className="min-w-0">
            <Typography
              as="div"
              className={cn(routine && 'text-content-secondary')}
              variant={routine ? 'body-md' : 'title-sm'}
            >
              {what}
              {routine && detail ? `, ${detail}` : null}
            </Typography>
            {detail && !routine ? (
              <Typography as="div" className="text-content-secondary" variant="body-sm">
                {detail}
              </Typography>
            ) : null}
          </div>
        </div>
      </div>
      <Typography as="span" className="shrink-0 text-content-secondary tabular-nums" variant="body-sm">
        {time}
      </Typography>
    </li>
  );
}
