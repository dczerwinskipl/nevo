// A theme without React, Nevo UI or a build: it reads the screen model and posts the form.
const screen = JSON.parse(document.getElementById('nevo-iam-screen').textContent);
const titles = {
  login: 'ACME sign in',
  'two-factor': 'Enter your code',
  'forgot-password': 'Forgotten password',
  'reset-password': 'New password',
  'password-changed': 'Password changed',
  'mfa-start': 'Protect your account',
  'mfa-confirm': 'Confirm your authenticator',
  'recovery-codes': 'Keep these codes',
  logout: 'Leave ACME?',
};
const fields = {
  login: [['User', 'UserName'], ['Password', 'Password', 'password']],
  'two-factor': [['Code', 'Code']],
  'forgot-password': [['User', 'UserName']],
  'reset-password': [['New password', 'Password', 'password']],
  'mfa-start': [['Authorization code', 'AuthorizationCode']],
  'mfa-confirm': [['Code', 'Code']],
};
const element = (tag, properties = {}, ...children) => {
  const node = Object.assign(document.createElement(tag), properties);
  node.append(...children);
  return node;
};

document.title = titles[screen.kind];
const main = element('main', {}, element('h1', {}, titles[screen.kind]));
if (screen.error) main.append(element('p', { role: 'alert' }, `Refused: ${screen.error}`));
if (screen.notice) main.append(element('p', {}, 'If the account exists, a message is on its way.'));
if (screen.sharedKey) main.append(element('p', {}, element('code', { id: 'shared-key' }, screen.sharedKey)));
for (const code of screen.recoveryCodes ?? []) main.append(element('p', {}, element('code', {}, code)));
if (screen.action) {
  const form = element('form', { method: 'post', action: screen.action });
  for (const [name, value] of Object.entries(screen.hidden))
    form.append(element('input', { type: 'hidden', name, value }));
  for (const [label, name, type = 'text'] of fields[screen.kind] ?? [])
    form.append(element('label', {}, label, element('input', { name, type })));
  form.append(element('button', {}, screen.kind === 'logout' ? 'Sign out' : 'Continue'));
  main.append(form);
}
if (screen.kind === 'login')
  main.append(element('p', {}, element('a', { href: screen.links.forgotPassword }, 'Forgot your password?')));
else if (screen.kind !== 'logout') main.append(element('p', {}, element('a', { href: screen.links.login }, 'Sign in')));
document.getElementById('root').replaceWith(main);
