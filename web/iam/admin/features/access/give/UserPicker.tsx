import { Combobox, ComboboxItem, defaultComboboxFilter, Field } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { usePickerLabels } from '../../../shared/form/usePickerLabels';
import { useUsers } from '../../users/read-model';

export function UserPicker({ onChange, value }: { onChange: (userId: string) => void; value: string }) {
  const { t } = useTranslation();
  const labels = usePickerLabels();
  const { users } = useUsers();

  return (
    <Field>
      <Field.Label>{t('user')}</Field.Label>
      <Combobox
        // The name is what the field shows, the e-mail finds the user too.
        filter={(name, query) =>
          defaultComboboxFilter(`${name} ${users.find((user) => user.name === name)?.email}`, query)
        }
        labels={labels}
        placeholder={t('assignRole.chooseUser')}
        value={value || null}
        onValueChange={(id) => onChange(id ?? '')}
      >
        {users.map(({ email, id, name }) => (
          <ComboboxItem description={email} key={id} value={id}>
            {name}
          </ComboboxItem>
        ))}
      </Combobox>
    </Field>
  );
}
