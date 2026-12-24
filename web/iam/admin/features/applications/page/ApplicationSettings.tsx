import { useTranslation } from 'react-i18next';

import { applicationOfClient } from '../../../made-up';
import { useFormat } from '../../../shared/format';
import { Act, Heading, Section, Sections } from '../../../shared/page/Section';
import { authority } from '../../../shared/session';
import { useEvents } from '../../events';
import type { Client } from '../api';
import { isConsole, kindOf } from '../client';
import { ClientTile } from '../ClientTile';
import { Address, AddressList } from './Address';
import { CopyAction } from './CopyAction';
import { RolesWithAccess } from './RolesWithAccess';
import { Setting } from './Setting';

/** The API of applications does not say when a secret was made, but the log does. */
function useSecretDate({ clientId }: Client) {
  const events = useEvents();

  return events.data?.find(
    ({ action, target }) => target === clientId && /^client\.(registered|secret-rotated)$/.test(action),
  )?.recordedAt;
}

export function ApplicationSettings({
  client,
  onAsk,
}: {
  client: Client;
  onAsk: (dialog: 'rotate' | 'redirects') => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const secretDate = useSecretDate(client);
  const kind = kindOf(client);
  const name = applicationOfClient(client);

  return (
    <div className="grid grid-cols-1 gap-8">
      <Heading lead={<ClientTile client={client} size="lg" />} name={name} summary={t(`client.${kind}`)} />
      <Sections>
        <Section title={t('configuration')}>
          <Setting
            action={<CopyAction name={t('client.server')} text={authority} />}
            label={t('client.server')}
          >
            <Address>{authority}</Address>
          </Setting>
          <Setting
            action={<CopyAction name={t('client.id')} text={client.clientId} />}
            label={t('client.id')}
          >
            {client.clientId}
          </Setting>
          {kind === 'browser' ? null : (
            <Setting
              action={<Act onClick={() => onAsk('rotate')}>{t('newSecret.submit')}</Act>}
              label={t('client.secret')}
            >
              {secretDate ? t('client.secretFrom', { when: format.day(secretDate) }) : null}
            </Setting>
          )}
        </Section>
        {kind === 'service' ? null : (
          <>
            <Section
              action={
                isConsole(client) ? undefined : <Act onClick={() => onAsk('redirects')}>{t('edit')}</Act>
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
