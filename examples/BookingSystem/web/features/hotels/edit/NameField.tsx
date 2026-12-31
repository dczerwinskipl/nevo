import { Field, InlineNote, TextInput, Typography } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { PresentValue } from '../../../shared/panel/PresentValue';
import type { NameDraft } from './useNameDraft';

/** The one field of a hotel, with what has to be known before saving. */
export function NameField({
  draft,
  taken,
  note,
  busy,
  present,
  onSubmit,
}: {
  draft: NameDraft;
  taken: boolean;
  note: string;
  busy: boolean;
  /** The present name, when the field holds something else. */
  present?: string;
  onSubmit: () => void;
}) {
  const { t } = useTranslation();
  const { fieldRef, ...field } = draft;

  return (
    <form
      className="grid gap-4"
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        onSubmit();
      }}
    >
      <Field invalid={field.error !== undefined}>
        <Field.Label>{t('hotels.name')}</Field.Label>
        <TextInput
          autoComplete="off"
          onChange={(event) => field.change(event.target.value)}
          placeholder={t('hotels.example')}
          readOnly={busy}
          ref={fieldRef}
          value={field.value}
        />
        {field.error ? <Field.Error>{t(`hotels.error.${field.error}`)}</Field.Error> : null}
        <PresentValue value={present} />
        {taken ? <InlineNote>{t('hotels.taken')}</InlineNote> : null}
      </Field>
      <Typography as="p" className="m-0 text-content-secondary" variant="body-sm">
        {note}
      </Typography>
    </form>
  );
}
