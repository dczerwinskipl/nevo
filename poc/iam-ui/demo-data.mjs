// Example applications and users for the PoC in Docker. Run once: node demo-data.mjs
// The users are made the way real ones are: the administrator invites them over the API, and each of them sets a password
// from the link in the container's log, signs in and perhaps turns MFA on.
import { execSync } from 'node:child_process';
import { createHash, createHmac, randomBytes, randomUUID } from 'node:crypto';
import { request } from 'node:https';

const ADMIN_PASSWORD = process.env.POC_ADMIN_PASSWORD ?? 'Admin123';
const PASSWORD = 'Nordwind123';
const CALLBACK = process.env.POC_CALLBACK ?? 'http://localhost:5190/callback';
const everywhere = null;
const [trade, logistics] = ['Nordwind Sp. z o.o.', 'Nordwind Logistics'];

const people = [
  { name: 'anna.kowalczyk', roles: [['accounting', [trade, logistics]], ['invoice-approval', [logistics]]], grants: [['reports.export', everywhere]], mfa: true },
  { name: 'jan.nowak', roles: [['sales', [trade]]] },
  { name: 'katarzyna.wojciechowska-brzezinska', roles: [['accounting', [trade]]], mfa: true, locked: true },
  { name: 'marek.lewandowski', roles: [['management', everywhere], ['iam-administrator']], mfa: true },
  { name: 'olena.shevchenko', roles: [['sales', [logistics]]] },
  { name: 'piotr.zielinski', roles: [['sales', [trade]]], inactive: true },
  { name: 'sylwia.dabrowska', roles: [['invoice-approval', [trade]]], mfa: true },
  { name: 'tomasz.wozniak', roles: [['sales', [trade]]], invited: true },
];

const site = (name) => `https://${name}.nordwind.example`;
const web = (clientId, displayName, name) => ({
  clientId, displayName, confidential: true, grantTypes: ['authorization_code'],
  redirectUris: [`${site(name)}/callback`], postLogoutRedirectUris: [site(name)], scopes: [],
});
const applications = [
  web('nordwind-invoices', 'Faktury', 'faktury'),
  web('nordwind-documents', 'Dokumenty', 'dokumenty'),
  web('nordwind-reports', 'Raporty', 'raporty'),
  { clientId: 'nordwind-erp', displayName: 'Integracja z ERP', confidential: true, grantTypes: ['client_credentials'], redirectUris: [], postLogoutRedirectUris: [], scopes: [] },
];

/** One browser: its cookies and the page IAM shows it. */
class Browser {
  #cookies = new Map();

  send(path, { form, json, token } = {}) {
    const body = form ? new URLSearchParams(form).toString() : json && JSON.stringify(json);
    const headers = { cookie: [...this.#cookies].map(([name, value]) => `${name}=${value}`).join('; ') };
    if (body) headers['content-type'] = form ? 'application/x-www-form-urlencoded' : 'application/json';
    if (token) headers.authorization = `Bearer ${token}`;
    // The development certificate of this computer, on this computer only.
    const options = { host: 'localhost', port: Number(process.env.POC_IAM_PORT ?? 7443), path, method: body ? 'POST' : 'GET', headers, rejectUnauthorized: false };

    return new Promise((resolve, reject) =>
      request(options, (response) => {
        for (const cookie of response.headers['set-cookie'] ?? []) {
          const [name, ...value] = cookie.split(';')[0].split('=');
          this.#cookies.set(name, value.join('='));
        }
        let text = '';
        response.setEncoding('utf8');
        response
          .on('data', (chunk) => (text += chunk))
          .on('end', () => resolve({ status: response.statusCode, location: response.headers.location, text }));
      })
        .on('error', reject)
        .end(body),
    );
  }

  async open(path, form) {
    const answer = await this.send(path, { form });
    const model = /id="nevo-iam-screen">(.*?)<\/script>/s.exec(answer.text)?.[1];

    return { ...answer, screen: model && JSON.parse(model) };
  }

  /** Fills in the form of a page, as its owner would. */
  async submit({ screen }, fields) {
    if (!screen) throw new Error('IAM showed no form.');

    return this.open(screen.action, { ...screen.hidden, ...fields });
  }

  async signIn(UserName, Password) {
    return this.submit(await this.open('/Account/Login'), { UserName, Password });
  }
}

const base64Url = (bytes) => bytes.toString('base64url');

/** The console's own way to a token: authorization code with PKCE. */
async function administrator() {
  const browser = new Browser();
  const verifier = base64Url(randomBytes(32));
  const signedIn = await browser.signIn('admin', ADMIN_PASSWORD);
  if (signedIn.status !== 302) throw new Error('admin cannot sign in. Is another password set, or MFA on?');
  const { location } = await browser.send(
    `/connect/authorize?${new URLSearchParams({
      response_type: 'code',
      client_id: 'iam-admin',
      redirect_uri: CALLBACK,
      scope: 'openid',
      state: 'demo-data',
      code_challenge: base64Url(createHash('sha256').update(verifier).digest()),
      code_challenge_method: 'S256',
    })}`,
  );
  const { text } = await browser.send('/connect/token', {
    form: {
      grant_type: 'authorization_code',
      client_id: 'iam-admin',
      redirect_uri: CALLBACK,
      code: new URL(location).searchParams.get('code'),
      code_verifier: verifier,
    },
  });
  const token = JSON.parse(text).access_token;

  return async (path, json) => {
    const answer = await browser.send(`/iam${path}`, { json, token });
    if (answer.status >= 300) throw new Error(`${path}: ${answer.status} ${answer.text}`);

    return answer.text ? JSON.parse(answer.text) : undefined;
  };
}

/** The message with the link: this host writes it to its log instead of sending it. */
async function linkFor(id) {
  for (let attempt = 0; attempt < 20; attempt++) {
    const log = execSync('docker compose logs --no-color iam', { cwd: import.meta.dirname, encoding: 'utf8', maxBuffer: 2 ** 28 });
    const link = [...log.matchAll(/Password reset link: (\S+)/g)].map(([, found]) => found).findLast((found) => found.includes(id));
    if (link) return link;
    await new Promise((resolve) => setTimeout(resolve, 250));
  }
  throw new Error(`No link for ${id} in the log.`);
}

/** The six digits an authenticator app shows now. */
function code(sharedKey) {
  const bits = [...sharedKey.replace(/\s/g, '').toUpperCase()]
    .map((letter) => 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(letter).toString(2).padStart(5, '0'))
    .join('');
  const key = Buffer.from(bits.match(/.{8}/g).map((byte) => Number.parseInt(byte, 2)));
  const time = Buffer.alloc(8);
  time.writeBigInt64BE(BigInt(Math.floor(Date.now() / 30_000)));
  const hash = createHmac('sha1', key).update(time).digest();

  return String((hash.readUInt32BE(hash[19] & 15) & 0x7fffffff) % 1_000_000).padStart(6, '0');
}

const expect = (kind, answer) => {
  if (answer.screen?.kind !== kind) throw new Error(`Expected the page ${kind}: ${answer.status} ${answer.text.slice(0, 300)}`);

  return answer;
};
const scope = (values) => ({ dimensions: { company: { values, unrestricted: values === everywhere } } });

const api = await administrator();
const registered = new Set((await api('/clients?take=500')).map(({ clientId }) => clientId));
for (const application of applications) {
  if (!registered.has(application.clientId)) await api('/clients', application);
  console.log(`${application.displayName}: ${registered.has(application.clientId) ? 'exists already' : 'ready'}`);
}
const known = new Set((await api('/accounts?skip=0&take=500')).map(({ userName }) => userName));
for (const { name, roles = [], grants = [], mfa, locked, inactive, invited } of people) {
  if (known.has(name)) {
    console.log(`${name}: exists already`);
    continue;
  }

  const id = randomUUID();
  const subject = { kind: 'user', id };
  await api('/accounts', { accountId: id, userName: name, email: `${name}@nordwind.example` });
  for (const [roleId, companies] of roles) {
    await api('/assignments', { subject, roleId, scope: companies === undefined ? { dimensions: {} } : scope(companies) });
  }
  for (const [permission, companies] of grants) await api('/grants', { subject, permission, scope: scope(companies) });

  if (!invited) {
    const browser = new Browser();
    expect('password-changed', await browser.submit(await browser.open(await linkFor(id)), { Password: PASSWORD }));
    const signedIn = await browser.signIn(name, PASSWORD);
    if (signedIn.status !== 302) throw new Error(`${name} cannot sign in: ${signedIn.screen?.error}`);
    if (mfa) {
      const confirm = expect('mfa-confirm', await browser.submit(await browser.open('/Account/Mfa'), {}));
      expect('recovery-codes', await browser.submit(confirm, { Code: code(confirm.screen.sharedKey) }));
    }
  }
  if (locked) for (let attempt = 0; attempt < 5; attempt++) await new Browser().signIn(name, 'not-the-password');
  if (inactive) await api('/accounts/deactivate', { accountId: id });
  console.log(`${name}: ready`);
}
console.log(`The password of all of them is ${PASSWORD}. jan.nowak and olena.shevchenko sign in without MFA.`);
