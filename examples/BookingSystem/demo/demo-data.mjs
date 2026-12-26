// Demo data for the booking system that the AppHost started: the users of the roles and a few rooms in two hotels.
//
//   node examples/BookingSystem/demo/demo-data.mjs monolith
//   node examples/BookingSystem/demo/demo-data.mjs microservices
//
// With a user name it only prints an access token of that user, for calls from a shell:
//
//   node examples/BookingSystem/demo/demo-data.mjs token rafal
//
// Everything goes through the same commands as a user's: the administrator of the identity host creates the accounts, each of
// them sets a password from the link in the test mailbox and signs in, and the hotel managers register the rooms. It can be
// run again: what exists is left as it is.
//
// With `claims-roles` the services take roles from a token and the identity host issues none, so set ROOMS_TOKEN to a
// `dotnet user-jwts` token of a hotel manager of both hotels (see docs/development/local-setup.md).
import { createHash, randomBytes } from 'node:crypto';
import http from 'node:http';
import https from 'node:https';

const [setup, user] = process.argv.slice(2);
if (setup !== 'monolith' && setup !== 'microservices' && !(setup === 'token' && user)) {
  console.error('Usage: node demo-data.mjs monolith|microservices|token <user>');
  process.exit(1);
}

const PASSWORD = process.env.DEMO_PASSWORD ?? 'Booking-demo-2026';
const ADMIN_PASSWORD = process.env.ADMIN_PASSWORD ?? PASSWORD;
const MAILBOX = process.env.MAILBOX_URL ?? 'http://localhost:7208';
const IDENTITY = 'https://localhost:7204';
const MONOLITH = 'http://localhost:7210';
const ROOMS = setup === 'monolith' ? MONOLITH : 'http://localhost:7211';
const REDIRECT = `${MONOLITH}/oauth2-redirect.html`; // of the client `web`, registered in both setups

const [A, B] = ['00000000-0000-0000-0000-00000000000a', '00000000-0000-0000-0000-00000000000b'];
// The same users and roles as `Authorization:LocalRoles` in the settings of the services.
const users = [
  { name: 'maria', role: 'hotel-manager', hotel: A },
  { name: 'ewa', role: 'hotel-manager', hotel: B },
  { name: 'rafal', role: 'reception', hotel: A },
  { name: 'piotr', role: 'maintenance-planner', hotel: A },
];
const rooms = [
  { roomId: '10000000-0000-0000-0000-000000000101', hotelId: A, name: 'A 101', capacity: 2, manager: 'maria' },
  { roomId: '10000000-0000-0000-0000-000000000102', hotelId: A, name: 'A 102', capacity: 3, manager: 'maria' },
  { roomId: '20000000-0000-0000-0000-000000000201', hotelId: B, name: 'B 201', capacity: 2, manager: 'ewa' },
];

/** One request; redirects are not followed. The development certificate of this computer is accepted for localhost only. */
function send(url, { method, headers = {}, body } = {}) {
  const target = new URL(url);
  const client = target.protocol === 'https:' ? https : http;
  const options = { method: method ?? (body ? 'POST' : 'GET'), headers, rejectUnauthorized: target.hostname !== 'localhost' };

  return new Promise((resolve, reject) =>
    client
      .request(target, options, (response) => {
        let text = '';
        response.setEncoding('utf8');
        response
          .on('data', (chunk) => (text += chunk))
          .on('end', () => resolve({ status: response.statusCode, headers: response.headers, text }));
      })
      .on('error', reject)
      .end(body),
  );
}

/** One browser at the identity host: its cookies and the form of the page it shows. */
class Browser {
  #cookies = new Map();

  async send(path, form) {
    const headers = { cookie: [...this.#cookies].map(([name, value]) => `${name}=${value}`).join('; ') };
    if (form) headers['content-type'] = 'application/x-www-form-urlencoded';
    const answer = await send(IDENTITY + path, { headers, body: form && new URLSearchParams(form).toString() });
    for (const cookie of answer.headers['set-cookie'] ?? []) {
      const [name, ...value] = cookie.split(';')[0].split('=');
      this.#cookies.set(name, value.join('='));
    }

    return answer;
  }

  /** Opens a page and fills in its form, as its owner would. */
  async fill(path, fields) {
    const page = await this.send(path);
    const model = /id="nevo-iam-screen">(.*?)<\/script>/s.exec(page.text)?.[1];
    if (!model) throw new Error(`${path}: no form (${page.status}).`);
    const { action, hidden } = JSON.parse(model);

    return this.send(action, { ...hidden, ...fields });
  }

  async signIn(UserName, Password) {
    return (await this.fill('/Account/Login', { UserName, Password })).status === 302;
  }

  /** Authorization code with PKCE, as the Swagger UI does it. */
  async token() {
    const verifier = randomBytes(32).toString('base64url');
    const query = new URLSearchParams({
      response_type: 'code',
      client_id: 'web',
      redirect_uri: REDIRECT,
      code_challenge: createHash('sha256').update(verifier).digest('base64url'),
      code_challenge_method: 'S256',
    });
    const { headers } = await this.send(`/connect/authorize?${query}`);
    const code = new URL(headers.location, IDENTITY).searchParams.get('code');
    if (!code) throw new Error(`No authorization code: ${headers.location}`);
    const answer = await this.send('/connect/token', {
      grant_type: 'authorization_code',
      client_id: 'web',
      redirect_uri: REDIRECT,
      code,
      code_verifier: verifier,
    });

    return JSON.parse(answer.text).access_token;
  }
}

async function mailbox(path) {
  const answer = await send(MAILBOX + path);
  if (answer.status !== 200) throw new Error(`Mailbox ${path}: ${answer.status}`);

  return JSON.parse(answer.text);
}

const newestMail = async (email) =>
  (await mailbox(`/api/v1/search?limit=1&query=${encodeURIComponent(`to:"${email}"`)}`)).messages[0];

const emailOf = (name) => `${name}@example.test`;

/** Sets the password of an account that has none, from the link of the first message after `before`. */
async function setPassword(name, password, before) {
  let mail;
  for (let attempt = 0; attempt < 40 && (!mail || mail.ID === before); attempt++) {
    await new Promise((resolve) => setTimeout(resolve, 250));
    mail = await newestMail(emailOf(name));
  }
  if (!mail || mail.ID === before) {
    throw new Error(`No password message for ${name} in ${MAILBOX}. The identity host also sends none after ` +
      'many sign-ins from one address: wait a minute and run the script again.');
  }
  // The subject says whether the account has a password already. One that somebody chose is not replaced.
  if (mail.Subject !== 'Set your password') {
    throw new Error(`${name} has another password. Set ${name === 'admin' ? 'ADMIN_PASSWORD' : 'DEMO_PASSWORD'}.`);
  }
  const link = new URL(/https?:\/\/\S+/.exec((await mailbox(`/api/v1/message/${mail.ID}`)).Text)[0]);
  await new Browser().fill(link.pathname + link.search, { Password: password });
}

// The identity host limits how many sign-ins and password requests one address may send in a minute: sign in once each.
const tokens = new Map();

/** The token of a user. An account that was left without a password gets one first. */
async function signedIn(name, password) {
  if (tokens.has(name)) return tokens.get(name);
  let browser = new Browser();
  if (!(await browser.signIn(name, password))) {
    const before = (await newestMail(emailOf(name)))?.ID;
    await new Browser().fill('/Account/ForgotPassword', { UserName: name });
    await setPassword(name, password, before);
    browser = new Browser();
    if (!(await browser.signIn(name, password))) throw new Error(`${name} cannot sign in with the new password.`);
  }
  tokens.set(name, await browser.token());

  return tokens.get(name);
}

async function api(url, token, body) {
  const headers = { authorization: `Bearer ${token}` };
  if (body) headers['content-type'] = 'application/json';

  return send(url, { headers, body: body && JSON.stringify(body) });
}

function succeeded(answer, what) {
  if (answer.status >= 300) throw new Error(`${what}: ${answer.status} ${answer.text}`);

  return answer.text ? JSON.parse(answer.text) : undefined;
}

if (setup === 'token') {
  console.log(await signedIn(user, user === 'admin' ? ADMIN_PASSWORD : PASSWORD));
  process.exit(0);
}

const admin = await signedIn('admin', ADMIN_PASSWORD);
const accounts = succeeded(await api(`${IDENTITY}/iam/accounts?take=500`, admin), 'List accounts');
const known = new Set(accounts.map(({ userName }) => userName));
for (const { name, role, hotel } of users) {
  if (!known.has(name)) {
    // The account id is the name: the local roles of the services are assigned to it.
    const account = { accountId: name, userName: name, email: emailOf(name) };
    const before = (await newestMail(account.email))?.ID;
    succeeded(await api(`${IDENTITY}/iam/accounts`, admin, account), `Create the account ${name}`);
    await setPassword(name, PASSWORD, before); // from the invitation
  }
  if (setup === 'monolith') {
    // Embedded IAM: the roles are in the database of the monolith. The services have theirs in their settings.
    const { assignments } = succeeded(await api(`${MONOLITH}/iam/access?kind=user&id=${name}`, admin), `Access of ${name}`);
    if (!assignments.some(({ roleId }) => roleId === role)) {
      const scope = { dimensions: { hotel: { values: [hotel], unrestricted: false } } };
      const assignment = { subject: { kind: 'user', id: name }, roleId: role, scope };
      succeeded(await api(`${MONOLITH}/iam/assignments`, admin, assignment), `Assign ${role} to ${name}`);
    }
  }
  console.log(`${name}: ${role} of hotel ${hotel.slice(-1).toUpperCase()}`);
}

for (const { manager, ...room } of rooms) {
  const token = process.env.ROOMS_TOKEN || (await signedIn(manager, PASSWORD));
  const answer = await api(`${ROOMS}/api/rooms`, token, room);
  if (answer.status === 409 && answer.text.includes('room.already-registered')) {
    console.log(`Room ${room.name}: exists already`);
  } else {
    succeeded(answer, `Register the room ${room.name}`);
    console.log(`Room ${room.name}: registered (${room.roomId})`);
  }
}
console.log(`The password of the demo users is ${PASSWORD}.`);
