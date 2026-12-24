import { Button, Field, InlineNote, PasswordInput, TextInput } from '@nevo/ui';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import type { LoginScreen } from '../contract';

/** A native form post: the host owns the session, the antiforgery check and the redirect. */
export function ScreenForm({
  children,
  error,
  screen,
  submit,
}: {
  children?: ReactNode;
  /** Replaces the text of the screen's error code. */
  error?: string;
  screen: LoginScreen;
  submit: string;
}) {
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);

  return (
    <form action={screen.action} className="grid gap-6" method="post" onSubmit={() => setPending(true)}>
      {Object.entries(screen.hidden).map(([name, value]) => (
        <input key={name} name={name} type="hidden" value={value} />
      ))}
      {screen.error ? (
        <InlineNote role="alert" tone="danger">
          {error ?? t(`error.${screen.error}`)}
        </InlineNote>
      ) : null}
      {children ? <div className="grid gap-5">{children}</div> : null}
      <Button aria-busy={pending} disabled={pending} type="submit" width="full">
        {submit}
      </Button>
    </form>
  );
}

export function TextField({
  label,
  required = true,
  ...input
}: {
  autoComplete: string;
  inputMode?: 'numeric';
  label: string;
  name: string;
  required?: boolean;
}) {
  return (
    <Field>
      <Field.Label>{label}</Field.Label>
      <TextInput autoCapitalize="none" required={required} spellCheck={false} {...input} />
    </Field>
  );
}

export function PasswordField({ autoComplete, label }: { autoComplete: string; label: string }) {
  return (
    <Field className="w-full">
      <Field.Label>{label}</Field.Label>
      <PasswordInput autoComplete={autoComplete} name="Password" required />
    </Field>
  );
}
