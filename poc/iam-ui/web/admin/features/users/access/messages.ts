import { defineMessages } from '../../../../shared/i18n';

export const accessMessages = defineMessages({
  en: {
    removePermission: 'Remove permission',
    directPermissions: 'Direct permissions',
    noGrants: 'No permissions given directly',
    direct: 'Direct',
    show: 'Show',
    effectivePermissions: 'Effective permissions',
    effectiveHint: 'The sum of roles and direct permissions',
    effectiveSummary_one: '{{count}} permission: {{applications}}',
    effectiveSummary_other: '{{count}} permissions: {{applications}}',
    noAccess: 'This user has no access to any application',
    noRoles: 'No roles assigned',
    assignRole: {
      title: 'Assign role',
      description: 'User: {{name}}',
      ofRole: 'Role: {{name}}',
      choose: 'Choose a role',
      chooseUser: 'Choose a user',
      submit: 'Assign',
    },
    grant: {
      title: 'Add permission',
      description: 'User: {{name}}',
      choose: 'Choose a permission',
      submit: 'Add',
    },
    remove: {
      what: '{{name}}, user: {{user}}',
      role: {
        title: 'Remove the role?',
        description: 'The user immediately loses the access that only this role gives.',
      },
      permission: {
        title: 'Remove the permission?',
        description: 'The user keeps it only if one of their roles gives it too.',
      },
    },
    restricted: 'Some permissions of this role apply to less',
    changeScope: {
      title: 'Change companies',
      description: '{{name}}, user: {{user}}',
      oldLeft: 'The new companies were added, but the previous ones were not removed',
    },
    done: {
      assignRole: 'Role assigned: {{name}}',
      grant: 'Permission added: {{name}}',
      remove: {
        role: 'Role removed: {{name}}',
        permission: 'Permission removed: {{name}}',
      },
      changeScope: 'Companies changed: {{name}}',
    },
  },
  pl: {
    removePermission: 'Usuń uprawnienie',
    directPermissions: 'Uprawnienia bezpośrednie',
    noGrants: 'Brak uprawnień nadanych bezpośrednio',
    direct: 'Bezpośrednio',
    show: 'Pokaż',
    effectivePermissions: 'Efektywne uprawnienia',
    effectiveHint: 'Suma ról i uprawnień bezpośrednich',
    effectiveSummary_one: '{{count}} uprawnienie: {{applications}}',
    effectiveSummary_few: '{{count}} uprawnienia: {{applications}}',
    effectiveSummary_many: '{{count}} uprawnień: {{applications}}',
    effectiveSummary_other: '{{count}} uprawnienia: {{applications}}',
    noAccess: 'Ten użytkownik nie ma dostępu do żadnej aplikacji',
    noRoles: 'Brak przypisanych ról',
    assignRole: {
      title: 'Przypisz rolę',
      description: 'Użytkownik: {{name}}',
      ofRole: 'Rola: {{name}}',
      choose: 'Wybierz rolę',
      chooseUser: 'Wybierz użytkownika',
      submit: 'Przypisz',
    },
    grant: {
      title: 'Dodaj uprawnienie',
      description: 'Użytkownik: {{name}}',
      choose: 'Wybierz uprawnienie',
      submit: 'Dodaj',
    },
    remove: {
      what: '{{name}}, użytkownik: {{user}}',
      role: {
        title: 'Odebrać rolę?',
        description: 'Użytkownik od razu straci dostęp, który daje mu tylko ta rola.',
      },
      permission: {
        title: 'Usunąć uprawnienie?',
        description: 'Użytkownik zachowa je tylko wtedy, gdy daje mu je też któraś z ról.',
      },
    },
    restricted: 'Część uprawnień tej roli ma węższy zakres',
    changeScope: {
      title: 'Zmień firmy',
      description: '{{name}}, użytkownik: {{user}}',
      oldLeft: 'Dodano nowe firmy, ale nie usunięto poprzednich',
    },
    done: {
      assignRole: 'Przypisano rolę: {{name}}',
      grant: 'Dodano uprawnienie: {{name}}',
      remove: {
        role: 'Odebrano rolę: {{name}}',
        permission: 'Usunięto uprawnienie: {{name}}',
      },
      changeScope: 'Zmieniono firmy: {{name}}',
    },
  },
});
