import { defineMessages } from '../../../shared/i18n';

export const applicationsMessages = defineMessages({
  en: {
    edit: 'Edit',
    lastUsed: 'Last used',
    configuration: 'Configuration',
    noApplication: 'This application does not exist',
    rolesWithAccess: 'Roles with access',
    noRolesWithAccess: 'No role gives access to this application',
    client: {
      web: 'Web application',
      browser: 'Browser application',
      service: 'Service',
      noUser: 'Connects without a user',
      server: 'IAM server address',
      id: 'Client ID',
      copyId: 'Copy client ID',
      secret: 'Client secret',
      secretFrom: 'Created {{when}}',
    },
    addresses: {
      title: 'Redirect addresses',
      signedIn: 'After sign-in',
      signedOut: 'After sign-out',
      hint: 'One address in a line.',
    },
    addApplication: { title: 'Add application', submit: 'Add' },
    newSecret: {
      title: 'Generate a new secret?',
      question:
        'The current secret stops working at once. {{name}} cannot connect until it gets the new one.',
      submit: 'Generate new',
      description: 'Copy it now. You will not see it again.',
      done: 'Done',
    },
    deleteApplication: {
      title: 'Delete the application?',
      description: 'Nobody will be able to sign in to {{name}}. This cannot be undone.',
      submit: 'Delete application',
    },
    done: {
      redirects: 'Addresses changed',
      deleteApplication: 'Application deleted: {{name}}',
    },
  },
  pl: {
    edit: 'Edytuj',
    lastUsed: 'Ostatnio używana',
    configuration: 'Konfiguracja',
    noApplication: 'Nie ma takiej aplikacji',
    rolesWithAccess: 'Role z dostępem',
    noRolesWithAccess: 'Żadna rola nie daje dostępu do tej aplikacji',
    client: {
      web: 'Aplikacja webowa',
      browser: 'Aplikacja przeglądarkowa',
      service: 'Usługa',
      noUser: 'Łączy się bez użytkownika',
      server: 'Adres serwera IAM',
      id: 'Identyfikator klienta',
      copyId: 'Kopiuj identyfikator klienta',
      secret: 'Klucz tajny klienta',
      secretFrom: 'Utworzony {{when}}',
    },
    addresses: {
      title: 'Adresy przekierowania',
      signedIn: 'Po zalogowaniu',
      signedOut: 'Po wylogowaniu',
      hint: 'Każdy adres w osobnym wierszu.',
    },
    addApplication: { title: 'Dodaj aplikację', submit: 'Dodaj' },
    newSecret: {
      title: 'Wygenerować nowy klucz tajny?',
      question:
        'Obecny klucz od razu przestanie działać. {{name}} nie połączy się, dopóki nie dostanie nowego.',
      submit: 'Wygeneruj nowy',
      description: 'Skopiuj go teraz. Później nie będzie można go odczytać.',
      done: 'Gotowe',
    },
    deleteApplication: {
      title: 'Usunąć aplikację?',
      description: 'Nikt nie zaloguje się do: {{name}}. Tej operacji nie można cofnąć.',
      submit: 'Usuń aplikację',
    },
    done: {
      redirects: 'Zmieniono adresy',
      deleteApplication: 'Usunięto aplikację: {{name}}',
    },
  },
});
