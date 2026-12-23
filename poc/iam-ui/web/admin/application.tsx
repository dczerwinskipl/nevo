import { Button, EmptyState, Typography } from '@nevo/ui';
import { getRouteApi, Link, useNavigate } from '@tanstack/react-router';
import { AppWindow, Copy } from 'lucide-react';
import { Fragment, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { deleteClient, rotateSecret, type Client } from './api';
import { ClientTile } from './applications';
import { kindOf, useClients, useEvents, useHolders, usePermissions, useRoles } from './data';
import { FormDialog, RedirectsDialog, SecretDialog } from './forms';
import { useFormat } from './format';
import { applicationOf, applicationOfClient } from './made-up';
import { useCopy, useNotify } from './notify';
import { Act, Faces, Heading, LoadingRows, Page, Section, Sections, useTrail } from './parts';
import { useRoleSummary } from './roles';
import { authority } from './session';

/** Changing or deleting the console here would lock everybody out of it. */
const isConsole = ({ clientId }: Client) => clientId === 'iam-admin';

const route = getRouteApi('/applications/$clientId');

export function ApplicationPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const notify = useNotify();
  const { clientId } = route.useParams();
  const clients = useClients();
  const client = clients.data?.find((item) => item.clientId === clientId);
  const [dialog, setDialog] = useState<'delete' | 'rotate' | 'redirects'>();
  const [secret, setSecret] = useState<string>();
  const rotated = useRef<string>(undefined);
  const name = client && applicationOfClient(client);
  const toList = () => void navigate({ to: '/applications' });
  const trail = useTrail(t('applications'), toList, name);
  const close = () => setDialog(undefined);

  return (
    <Page
      back={{ label: t('backTo', { name: t('applications') }), onBack: toList }}
      contentClassName="py-6"
      error={clients.error}
      header={{
        actions:
          client && !isConsole(client)
            ? [
                {
                  id: 'delete',
                  label: t('deleteApplication.submit'),
                  tone: 'danger',
                  onPress: () => setDialog('delete'),
                },
              ]
            : undefined,
        as: 'span',
        identityContent: trail,
        title: t('application'),
      }}
      onRetry={clients.refetch}
    >
      {client ? (
        <Content client={client} onAsk={setDialog} />
      ) : clients.isPending ? (
        <LoadingRows />
      ) : (
        <EmptyState
          actions={
            <Button variant="secondary" onClick={toList}>
              {t('backTo', { name: t('applications') })}
            </Button>
          }
          icon={AppWindow}
          title={t('noApplication')}
          variant="pane"
        />
      )}
      {client && dialog === 'redirects' ? <RedirectsDialog client={client} onClose={close} /> : null}
      {client && dialog === 'rotate' ? (
        <FormDialog
          description={t('newSecret.question', { name })}
          submit={async () => {
            rotated.current = (await rotateSecret(clientId)).clientSecret ?? undefined;
          }}
          submitLabel={t('newSecret.submit')}
          title={t('newSecret.title')}
          onClose={close}
          onDone={() => setSecret(rotated.current)}
        />
      ) : null}
      {client && dialog === 'delete' ? (
        <FormDialog
          danger
          description={t('deleteApplication.description', { name })}
          submit={() => deleteClient(clientId)}
          submitLabel={t('deleteApplication.submit')}
          title={t('deleteApplication.title')}
          onClose={close}
          onDone={() => {
            notify(t('done.deleteApplication', { name }));
            toList();
          }}
        />
      ) : null}
      {secret ? <SecretDialog secret={secret} onClose={() => setSecret(undefined)} /> : null}
    </Page>
  );
}

function Content({
  client,
  onAsk,
}: {
  client: Client;
  onAsk: (dialog: 'rotate' | 'redirects') => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const copy = useCopy();
  const events = useEvents();
  // The API of applications does not say when a secret was made, but the log does.
  const secretMade = events.data?.find(
    ({ action, target }) =>
      target === client.clientId && /^client\.(registered|secret-rotated)$/.test(action),
  );
  const kind = kindOf(client);
  const name = applicationOfClient(client);
  const copied = (label: string, text: string) => (
    <Act leadingIcon={Copy} onClick={() => void copy(label, text)}>
      {t('copy')}
    </Act>
  );

  return (
    <div className="grid grid-cols-1 gap-8">
      <Heading lead={<ClientTile client={client} size="lg" />} name={name} summary={t(`client.${kind}`)} />
      <Sections>
        <Section title={t('configuration')}>
          <Setting action={copied(t('client.server'), authority)} label={t('client.server')}>
            <Address>{authority}</Address>
          </Setting>
          <Setting action={copied(t('client.id'), client.clientId)} label={t('client.id')}>
            {client.clientId}
          </Setting>
          {kind === 'browser' ? null : (
            <Setting
              action={<Act onClick={() => onAsk('rotate')}>{t('newSecret.submit')}</Act>}
              label={t('client.secret')}
            >
              {secretMade ? t('client.secretFrom', { when: format.day(secretMade.recordedAt) }) : null}
            </Setting>
          )}
        </Section>
        {kind === 'service' ? null : (
          <>
            <Section
              action={
                isConsole(client) ? undefined : (
                  <Act onClick={() => onAsk('redirects')}>{t('edit')}</Act>
                )
              }
              title={t('addresses.title')}
            >
              <Setting label={t('addresses.signedIn')}>
                <AddressList addresses={client.redirectUris} />
              </Setting>
              {client.postLogoutRedirectUris.length ? (
                <Setting label={t('addresses.signedOut')}>
                  <AddressList addresses={client.postLogoutRedirectUris} />
                </Setting>
              ) : null}
            </Section>
            <RolesWithAccess application={name} />
          </>
        )}
      </Sections>
    </div>
  );
}

function RolesWithAccess({ application }: { application: string }) {
  const { t } = useTranslation();
  const format = useFormat();
  const permissions = usePermissions();
  const roles = useRoles();
  const { holders } = useHolders();
  const summary = useRoleSummary();
  const own = new Set(
    (permissions.data ?? [])
      .filter((permission) => applicationOf(permission) === application)
      .map(({ permission }) => permission),
  );
  const allowing = (roles.data ?? [])
    .filter((role) => role.permissions.some((permission) => own.has(permission)))
    .sort((a, b) => format.role(a).localeCompare(format.role(b)));

  return (
    <Section
      empty={!roles.isPending && !permissions.isPending && allowing.length === 0 && t('noRolesWithAccess')}
      title={t('rolesWithAccess')}
    >
      {allowing.map((role) => (
        <li className="flex min-h-14 min-w-0 items-center gap-3 py-3" key={role.roleId}>
          <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-6 gap-y-0.5 @min-[44rem]/page:grid-cols-[14rem_minmax(0,1fr)] @min-[44rem]/page:items-center">
            <Typography as="h3" variant="title-sm">
              <Link params={{ roleId: role.roleId }} to="/roles/$roleId">
                {format.role(role)}
              </Link>
            </Typography>
            <Typography as="div" className="text-content-secondary" variant="body-sm">
              {summary(role)}
            </Typography>
          </div>
          <Typography as="div" className="shrink-0 text-content-secondary" variant="body-sm">
            <Faces names={holders(role.roleId).map(({ user }) => user.name)} />
          </Typography>
        </li>
      ))}
    </Section>
  );
}

/** One value a developer needs: label, value, copy. */
const Setting = ({ action, children, label }: { action?: ReactNode; children: ReactNode; label: string }) => (
  <li className="flex min-h-14 min-w-0 items-center gap-3 py-3">
    <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-6 gap-y-1 @min-[44rem]/page:grid-cols-[14rem_minmax(0,1fr)]">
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

const AddressList = ({ addresses }: { addresses: string[] }) =>
  addresses.map((address) => (
    <div key={address}>
      <Address>{address}</Address>
    </div>
  ));

/** An address wraps after a dot or a slash, never inside a word. */
const Address = ({ children }: { children: string }) =>
  children.split(/(?<=[./])(?=[^./])/).map((part, index) => (
    <Fragment key={index}>
      {index ? <wbr /> : null}
      {part}
    </Fragment>
  ));
