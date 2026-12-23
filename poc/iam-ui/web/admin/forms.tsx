import {
  Button,
  Dialog,
  DialogBody,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
  Field,
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
  TextArea,
  TextInput,
  Typography,
} from '@nevo/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useRef, useState, type FormEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import {
  assignRole,
  changeRedirects,
  createAccount,
  createRole,
  grantPermission,
  registerClient,
  revokeAssignment,
  revokeGrant,
  type Client,
  type Scope,
} from './api';
import { useClients, usePermissions, useRoles, useUsers, type ClientKind, type User } from './data';
import { useFormat } from './format';
import { applicationOf } from './made-up';
import { useCopy, useNotify } from './notify';
import { ActionError } from './parts';

/** Everything a dialog with a form does besides its fields: send, say what went wrong, close, refresh. */
export function FormDialog({
  children,
  danger = false,
  description,
  onClose,
  onDone,
  ready = true,
  submit,
  submitLabel,
  title,
}: {
  children?: ReactNode;
  danger?: boolean;
  description?: string;
  onClose: () => void;
  onDone?: () => void;
  ready?: boolean;
  submit: (form: FormData) => Promise<unknown>;
  submitLabel: string;
  title: string;
}) {
  const { t } = useTranslation();
  const queries = useQueryClient();
  const send = useMutation({
    mutationFn: submit,
    onSuccess: async () => {
      onClose();
      onDone?.();
      await queries.invalidateQueries();
    },
  });
  const onSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    send.mutate(new FormData(event.currentTarget));
  };

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent labels={{ close: t('close') }}>
        <form className="contents" onSubmit={onSubmit}>
          <DialogHeader>
            <DialogTitle>{title}</DialogTitle>
            {description ? <DialogDescription>{description}</DialogDescription> : null}
          </DialogHeader>
          {children || send.error ? (
            <DialogBody>
              <div className="grid gap-5">
                <ActionError error={send.error} />
                {children}
              </div>
            </DialogBody>
          ) : null}
          <DialogFooter>
            <Button type="button" variant="secondary" onClick={onClose}>
              {t('cancel')}
            </Button>
            <Button
              disabled={send.isPending || !ready}
              type="submit"
              variant={danger ? 'destructive' : 'primary'}
            >
              {submitLabel}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}

function Choice({
  label,
  onChange,
  options,
  placeholder,
  value,
}: {
  label: string;
  onChange: (value: string) => void;
  options: readonly (readonly [value: string, label: string])[];
  placeholder?: string;
  value: string;
}) {
  return (
    <Field>
      <Field.Label>{label}</Field.Label>
      <Select value={value} onValueChange={onChange}>
        <SelectTrigger>
          <SelectValue placeholder={placeholder} />
        </SelectTrigger>
        <SelectContent>
          {options.map(([id, name]) => (
            <SelectItem key={id} value={id}>
              {name}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
    </Field>
  );
}

const split = (text: string) =>
  text
    .split(',')
    .map((part) => part.trim())
    .filter(Boolean);

/** Where the access applies. The dimensions come from the permissions, so an application brings its own. */
function useScope(dimensions: readonly string[], initial?: Scope) {
  const { t } = useTranslation();
  const format = useFormat();
  const [limits, setLimits] = useState<Record<string, string | undefined>>(() =>
    Object.fromEntries(
      Object.entries(initial?.dimensions ?? {}).map(([id, { unrestricted, values }]) => [
        id,
        unrestricted ? undefined : (values ?? []).join(', '),
      ]),
    ),
  );
  const scope: Scope = {
    dimensions: Object.fromEntries(
      dimensions.map((id) => [
        id,
        limits[id] === undefined
          ? { values: null, unrestricted: true }
          : { values: split(limits[id]), unrestricted: false },
      ]),
    ),
  };
  const fields = dimensions.map((id) => {
    const text = limits[id];

    return (
      <div className="grid gap-3" key={id}>
        <Choice
          label={format.dimension(id)}
          options={[
            ['all', t('scope.all')],
            ['some', t('scope.some')],
          ]}
          value={text === undefined ? 'all' : 'some'}
          onChange={(value) => setLimits({ ...limits, [id]: value === 'all' ? undefined : '' })}
        />
        {text === undefined ? null : (
          <Field>
            <TextInput
              aria-label={format.dimension(id)}
              autoFocus
              placeholder={t('scope.placeholder')}
              value={text}
              onChange={(event) => setLimits({ ...limits, [id]: event.target.value })}
            />
            <Field.Description>{t('scope.hint')}</Field.Description>
          </Field>
        )}
      </div>
    );
  });
  const ready = dimensions.every((id) => limits[id] === undefined || split(limits[id]).length > 0);

  return { fields, ready, scope };
}

/** The dimensions of everything a role allows. */
function useRoleDimensions(roleId: string): string[] {
  const roles = useRoles();
  const permissions = usePermissions();
  const allowed = roles.data?.find((role) => role.roleId === roleId)?.permissions ?? [];

  return [
    ...new Set(
      (permissions.data ?? [])
        .filter(({ permission }) => allowed.includes(permission))
        .flatMap(({ dimensions }) => dimensions),
    ),
  ];
}

function useRoleOptions() {
  const format = useFormat();
  const roles = useRoles();

  return (roles.data ?? [])
    .map((role) => [role.roleId, format.role(role)] as const)
    .sort((a, b) => a[1].localeCompare(b[1]));
}

const NO_ROLE = '-';

/** A new person is ready to work after one step: who they are and what they may do. */
export function AddUserDialog({
  onClose,
  onDone,
}: {
  onClose: () => void;
  onDone: (id: string) => void;
}) {
  const { t } = useTranslation();
  const notify = useNotify();
  const [roleId, setRoleId] = useState(NO_ROLE);
  const { fields, ready, scope } = useScope(useRoleDimensions(roleId));
  const options = useRoleOptions();
  const [id] = useState(() => crypto.randomUUID());
  // Two requests: when only the role was refused, a second try must not create the user again.
  const created = useRef(false);

  return (
    <FormDialog
      description={t('addUser.description')}
      ready={ready}
      submit={async (form) => {
        const email = String(form.get('email'));
        if (!created.current) {
          await createAccount(id, String(form.get('userName')), email);
          created.current = true;
        }
        if (roleId !== NO_ROLE) {
          await assignRole(id, roleId, scope);
        }
        notify(t('done.invite', { email }));
      }}
      submitLabel={t('addUser.submit')}
      title={t('addUser.title')}
      onClose={onClose}
      onDone={() => onDone(id)}
    >
      <Field>
        <Field.Label>{t('userName')}</Field.Label>
        <TextInput
          autoCapitalize="none"
          autoComplete="off"
          name="userName"
          placeholder={t('addUser.example')}
          required
          spellCheck={false}
        />
      </Field>
      <Field>
        <Field.Label>{t('email')}</Field.Label>
        <TextInput autoComplete="off" name="email" required type="email" />
      </Field>
      <Choice
        label={t('role_one')}
        options={[[NO_ROLE, t('addUser.noRole')], ...options]}
        value={roleId}
        onChange={setRoleId}
      />
      {fields}
    </FormDialog>
  );
}

/** From the user the role is chosen, from the role the user. */
export function AssignRoleDialog({
  onClose,
  roleId: givenRole,
  user: givenUser,
}: {
  onClose: () => void;
  roleId?: string;
  user?: User;
}) {
  const { t } = useTranslation();
  const notify = useNotify();
  const roles = useRoleOptions();
  const { users } = useUsers();
  const [roleId, setRoleId] = useState(givenRole ?? '');
  const [userId, setUserId] = useState(givenUser?.id ?? '');
  const { fields, ready, scope } = useScope(useRoleDimensions(roleId));
  const role = roles.find(([id]) => id === roleId)?.[1] ?? '';

  return (
    <FormDialog
      description={
        givenUser
          ? t('assignRole.description', { name: givenUser.name })
          : t('assignRole.ofRole', { name: role })
      }
      ready={ready && roleId !== '' && userId !== ''}
      submit={() => assignRole(userId, roleId, scope)}
      submitLabel={t('assignRole.submit')}
      title={t('assignRole.title')}
      onClose={onClose}
      onDone={() => notify(t('done.assignRole', { name: role }))}
    >
      {givenUser ? (
        <Choice
          label={t('role_one')}
          options={roles}
          placeholder={t('assignRole.choose')}
          value={roleId}
          onChange={setRoleId}
        />
      ) : (
        <Choice
          label={t('user')}
          options={users.map(({ id, name }) => [id, name] as const)}
          placeholder={t('assignRole.chooseUser')}
          value={userId}
          onChange={setUserId}
        />
      )}
      {fields}
    </FormDialog>
  );
}

/** Where a role or a permission of a user applies. The API cannot change it, so the new one comes before the old one goes. */
export function ScopeDialog({
  access,
  kind,
  name,
  onClose,
  user,
}: {
  access: { id: string; scope: Scope; sourceIds: string[] };
  kind: 'role' | 'permission';
  name: string;
  onClose: () => void;
  user: User;
}) {
  const { t } = useTranslation();
  const notify = useNotify();
  const { fields, ready, scope } = useScope(Object.keys(access.scope.dimensions), access.scope);

  return (
    <FormDialog
      description={t('changeScope.description', { name, user: user.name })}
      ready={ready}
      submit={async () => {
        await (kind === 'role' ? assignRole : grantPermission)(user.id, access.id, scope);
        for (const id of access.sourceIds) {
          await (kind === 'role' ? revokeAssignment : revokeGrant)(id);
        }
      }}
      submitLabel={t('save')}
      title={t('changeScope.title')}
      onClose={onClose}
      onDone={() => notify(t('done.changeScope', { name }))}
    >
      {fields}
    </FormDialog>
  );
}

/** "Obsługa klienta" is `obsluga-klienta`. */
const slug = (text: string) =>
  text
    .toLowerCase()
    .replace(/ł/g, 'l')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-|-$/g, '');

/** A new role is empty, a copy starts with the permissions of the first one. */
export function CreateRoleDialog({
  from,
  onClose,
  onDone,
}: {
  from?: { name: string; permissions: string[] };
  onClose: () => void;
  onDone: (roleId: string) => void;
}) {
  const { t } = useTranslation();
  const notify = useNotify();
  const roles = useRoles();
  const [name, setName] = useState(from ? t('createRole.copyOf', { name: from.name }) : '');
  const id = freeId(name, roles.data?.map(({ roleId }) => roleId));

  return (
    <FormDialog
      description={t(from ? 'createRole.copyDescription' : 'createRole.description')}
      ready={id !== ''}
      submit={() => createRole(id, name.trim(), from?.permissions ?? [])}
      submitLabel={t('createRole.submit')}
      title={t(from ? 'createRole.copyTitle' : 'createRole.title')}
      onClose={onClose}
      onDone={() => {
        notify(t('done.createRole', { name: name.trim() }));
        onDone(id);
      }}
    >
      <Field>
        <Field.Label>{t('name')}</Field.Label>
        <TextInput
          autoComplete="off"
          autoFocus
          value={name}
          onChange={(event) => setName(event.target.value)}
        />
      </Field>
    </FormDialog>
  );
}

/** An id made of a name, with a number when another one has it. */
function freeId(name: string, taken: string[] = []) {
  const base = slug(name);
  let id = base;
  for (let next = 2; taken.includes(id); next++) {
    id = `${base}-${next}`;
  }

  return id;
}

const lines = (text: string) =>
  text
    .split('\n')
    .map((line) => line.trim())
    .filter(Boolean);
const areAddresses = (addresses: string[]) => addresses.every((address) => URL.canParse(address));

function Addresses({
  label,
  onChange,
  placeholder,
  value,
}: {
  label: string;
  onChange: (value: string) => void;
  placeholder?: string;
  value: string;
}) {
  const { t } = useTranslation();

  return (
    <Field>
      <Field.Label>{label}</Field.Label>
      <TextArea
        autoCapitalize="none"
        placeholder={placeholder}
        rows={3}
        spellCheck={false}
        value={value}
        onChange={(event) => onChange(event.target.value)}
      />
      <Field.Description>{t('addresses.hint')}</Field.Description>
    </Field>
  );
}

export interface NewSecret {
  clientId: string;
  secret: string | null;
}

export function AddApplicationDialog({
  onClose,
  onCreated,
}: {
  onClose: () => void;
  onCreated: (created: NewSecret) => void;
}) {
  const { t } = useTranslation();
  const [name, setName] = useState('');
  const [typedId, setTypedId] = useState<string>();
  const [kind, setKind] = useState<ClientKind>('web');
  const [signedIn, setSignedIn] = useState('');
  const [signedOut, setSignedOut] = useState('');
  const created = useRef<NewSecret>(undefined);
  const clients = useClients();
  const clientId = typedId ?? freeId(name, clients.data?.map((client) => client.clientId));
  const service = kind === 'service';
  const [redirects, afterSignOut] = service ? [[], []] : [lines(signedIn), lines(signedOut)];

  return (
    <FormDialog
      ready={
        name.trim() !== '' &&
        clientId !== '' &&
        areAddresses([...redirects, ...afterSignOut]) &&
        (service || redirects.length > 0)
      }
      submit={async () => {
        const answer = await registerClient({
          clientId,
          displayName: name.trim(),
          confidential: kind !== 'browser',
          grantTypes: [service ? 'client_credentials' : 'authorization_code'],
          redirectUris: redirects,
          postLogoutRedirectUris: afterSignOut,
        });
        created.current = { clientId: answer.clientId, secret: answer.clientSecret };
      }}
      submitLabel={t('addApplication.submit')}
      title={t('addApplication.title')}
      onClose={onClose}
      onDone={() => onCreated(created.current!)}
    >
      <Field>
        <Field.Label>{t('name')}</Field.Label>
        <TextInput autoComplete="off" autoFocus value={name} onChange={(event) => setName(event.target.value)} />
      </Field>
      <Field>
        <Field.Label>{t('client.id')}</Field.Label>
        <TextInput
          autoCapitalize="none"
          autoComplete="off"
          spellCheck={false}
          value={clientId}
          onChange={(event) => setTypedId(event.target.value)}
        />
      </Field>
      <Choice
        label={t('type')}
        options={(['web', 'browser', 'service'] as const).map((key) => [key, t(`client.${key}`)] as const)}
        value={kind}
        onChange={(value) => setKind(value as ClientKind)}
      />
      {service ? null : (
        <>
          <Addresses
            label={t('addresses.signedIn')}
            placeholder="https://"
            value={signedIn}
            onChange={setSignedIn}
          />
          <Addresses label={t('addresses.signedOut')} value={signedOut} onChange={setSignedOut} />
        </>
      )}
    </FormDialog>
  );
}

/** The API changes the addresses after sign-in only. */
export function RedirectsDialog({ client, onClose }: { client: Client; onClose: () => void }) {
  const { t } = useTranslation();
  const notify = useNotify();
  const [text, setText] = useState(client.redirectUris.join('\n'));
  const addresses = lines(text);

  return (
    <FormDialog
      ready={addresses.length > 0 && areAddresses(addresses)}
      submit={() => changeRedirects(client.clientId, addresses)}
      submitLabel={t('save')}
      title={t('addresses.title')}
      onClose={onClose}
      onDone={() => notify(t('done.redirects'))}
    >
      <Addresses label={t('addresses.signedIn')} value={text} onChange={setText} />
    </FormDialog>
  );
}

/** The one time a secret can be read. */
export function SecretDialog({ onClose, secret }: { onClose: () => void; secret: string }) {
  const { t } = useTranslation();
  const copy = useCopy();

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent labels={{ close: t('close') }}>
        <DialogHeader>
          <DialogTitle>{t('client.secret')}</DialogTitle>
          <DialogDescription>{t('newSecret.description')}</DialogDescription>
        </DialogHeader>
        <DialogBody>
          <Typography className="[overflow-wrap:anywhere]" variant="body-md">
            {secret}
          </Typography>
        </DialogBody>
        <DialogFooter>
          <Button variant="secondary" onClick={onClose}>
            {t('newSecret.done')}
          </Button>
          <Button onClick={() => void copy(t('client.secret'), secret)}>{t('copy')}</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

export function GrantPermissionDialog({ onClose, user }: { onClose: () => void; user: User }) {
  const { t } = useTranslation();
  const format = useFormat();
  const notify = useNotify();
  const permissions = usePermissions();
  const [id, setId] = useState('');
  const chosen = permissions.data?.find(({ permission }) => permission === id);
  const { fields, ready, scope } = useScope(chosen?.dimensions ?? []);

  return (
    <FormDialog
      description={t('grant.description', { name: user.name })}
      ready={ready && Boolean(chosen)}
      submit={() => grantPermission(user.id, id, scope)}
      submitLabel={t('grant.submit')}
      title={t('grant.title')}
      onClose={onClose}
      onDone={() => notify(t('done.grant', { name: chosen ? format.permission(chosen) : id }))}
    >
      <Choice
        label={t('permission_one')}
        options={(permissions.data ?? [])
          .filter(({ status }) => status === 'Active')
          .map((permission) => [
            permission.permission,
            `${applicationOf(permission)}: ${format.permission(permission)}`,
          ])}
        placeholder={t('grant.choose')}
        value={id}
        onChange={setId}
      />
      {fields}
    </FormDialog>
  );
}
