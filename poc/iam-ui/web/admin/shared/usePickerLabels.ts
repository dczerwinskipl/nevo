import { useTranslation } from 'react-i18next';

/** What Nevo UI says in its searchable fields. */
export function usePickerLabels() {
  const { t } = useTranslation();

  return {
    showOptions: t('picker.show'),
    noResults: t('picker.none'),
    loading: t('picker.loading'),
    remove: (name: string) => t('picker.remove', { name }),
  };
}
