// Sets the first password of `admin` as its owner would: "Forgot your password?", then the link from the mailbox.
// Needed only without Poc:AdminPassword: node first-password.mjs '<password>'
import { request } from 'node:https';

import { nextLink } from './mailbox.mjs';

const password = process.argv[2];
if (!password) throw new Error('Give a password.');
const cookies = new Map();
const call = (path, form) =>
  new Promise((resolve, reject) => {
    const body = form && new URLSearchParams(form).toString();
    const headers = { cookie: [...cookies].map(([k, v]) => `${k}=${v}`).join('; ') };
    if (body) headers['content-type'] = 'application/x-www-form-urlencoded';
    // The development certificate of this machine, on this machine only.
    const options = { host: 'localhost', port: 7443, path, method: body ? 'POST' : 'GET', headers, rejectUnauthorized: false };
    request(options, (response) => {
      for (const cookie of response.headers['set-cookie'] ?? []) {
        const [name, ...value] = cookie.split(';')[0].split('=');
        cookies.set(name, value.join('='));
      }
      let html = '';
      response.on('data', (chunk) => (html += chunk)).on('end', () => {
        const model = /id="nevo-iam-screen">(.*?)<\/script>/s.exec(html)?.[1];
        model ? resolve(JSON.parse(model)) : reject(new Error(`${path}: ${response.statusCode}`));
      });
    }).on('error', reject).end(body);
  });

const forgot = await call('/Account/ForgotPassword');
const link = await nextLink('admin@example.test');
await call(forgot.action, { ...forgot.hidden, UserName: 'admin' });
const { pathname, search } = new URL(await link());
const reset = await call(pathname + search);
const done = await call(reset.action, { ...reset.hidden, Password: password });
if (done.kind !== 'password-changed') throw new Error(`Refused: ${done.error}`);
console.log('Sign in at http://localhost:5190 as admin.');
