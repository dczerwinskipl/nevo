// Demo data for the booking system that the AppHost started: the users of the roles, the names of two hotels, a few rooms in
// them and reservations in the coming weeks.
//
//   node examples/BookingSystem/demo/demo-data.mjs monolith
//   node examples/BookingSystem/demo/demo-data.mjs microservices
//
// With a user name it only prints an access token of that user, for calls from a shell:
//
//   node examples/BookingSystem/demo/demo-data.mjs token rafal
//
// Everything goes through the same commands as a user's: the administrator of the identity host creates the accounts, each of
// them sets a password from the link in the test mailbox and signs in, the hotel managers name their hotels and register the
// rooms, and reception reserves. It can be run again: what exists is left as it is, and only missing reservations are made.
//
// With `claims-roles` the services take roles from a token and the identity host issues none, so set ROOMS_TOKEN to a
// `dotnet user-jwts` token of a hotel manager of both hotels (see docs/development/local-setup.md). The script then leaves out
// the names of the hotels and the reservations.
import { createHash, randomBytes, randomUUID } from 'node:crypto';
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
const RESERVATIONS = setup === 'monolith' ? MONOLITH : 'http://localhost:7213';
const REDIRECT = `${MONOLITH}/api/swagger/oauth2-redirect.html`; // of the client `web`, registered in both setups

// C gets no name and no rooms: it is there to try out the hotels on the screens.
const [A, B, C] = ['a', 'b', 'c'].map((last) => `00000000-0000-0000-0000-00000000000${last}`);
// The same users and roles as `Authorization:LocalRoles` in the settings of the services.
const users = [
  { name: 'maria', roles: [['hotel-manager', A]] },
  { name: 'ewa', roles: [['hotel-manager', B]] },
  { name: 'rafal', roles: [['reception', A]] },
  { name: 'piotr', roles: [['maintenance-planner', A]] },
  { name: 'anna', roles: [['reception', A], ['hotel-manager', B], ['hotel-manager', C]] },
];
const hotels = [
  { hotelId: A, name: 'Hotel A', manager: 'maria' },
  { hotelId: B, name: 'Hotel B', manager: 'ewa' },
];
const rooms = [
  { roomId: '10000000-0000-0000-0000-000000000101', hotelId: A, name: 'A 101', capacity: 2, manager: 'maria' },
  { roomId: '10000000-0000-0000-0000-000000000102', hotelId: A, name: 'A 102', capacity: 3, manager: 'maria' },
  { roomId: '20000000-0000-0000-0000-000000000201', hotelId: B, name: 'B 201', capacity: 2, manager: 'ewa' },
];

// The days the script looks at and reserves in, and the length of each stay.
const COMING_DAYS = 90;
const NIGHTS = 3;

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

const day = (fromToday) => new Date(Date.now() + fromToday * 86_400_000).toISOString().slice(0, 10);

function operationId() {
  const time = Date.now().toString(16).padStart(12, '0');
  return `${time.slice(0, 8)}-${time.slice(8)}-7${randomUUID().slice(15)}`;
}

/**
 * One reservation of hotel A of each kind that the screens show, made by reception. Only a kind that is missing in the coming
 * weeks is made. A waiting one counts while it has time left; a proposal counts also when its time ran out.
 */
async function reserve() {
  const token = await signedIn('rafal', PASSWORD);
  const reservations = `${RESERVATIONS}/api/reservations`;
  const found = async (view) => {
    const query = new URLSearchParams({ hotelId: A, view, start: day(1), end: day(COMING_DAYS), take: '100' });

    return succeeded(await api(`${reservations}/find?${query}`, token), `Find the ${view} reservations`).items;
  };

  async function change(path, body) {
    const current = succeeded(await api(`${reservations}/${body.reservationId}`, token), 'Read the reservation');
    return api(reservations + path, token, { ...body, hotelId: current.hotelId, version: current.version, operationId: operationId() });
  }

  const act = async (path, body, what) => succeeded(await change(path, body), what);

  /** Asks for days until a room is free for them. A room registered a moment ago is not known to Availability at once. */
  async function onFreeDays(ask) {
    let answer;
    let unknown = 0;
    for (let first = 7; first + NIGHTS < COMING_DAYS; first += NIGHTS) {
      for (const { roomId } of rooms.filter(({ hotelId }) => hotelId === A)) {
        do {
          answer = await ask(roomId, day(first), day(first + NIGHTS));
          if (!answer.text.includes('room.unknown') || ++unknown > 60) break;
          await new Promise((resolve) => setTimeout(resolve, 500));
        } while (true);
        if (!answer.text.includes('room.not-available')) return answer;
      }
    }

    return answer;
  }

  async function reserved(what) {
    const reservationId = randomUUID();
    const answer = await onFreeDays((roomId, start, end) =>
      api(reservations, token, { operationId: operationId(), reservationId, hotelId: A, roomId, start, end }));
    succeeded(answer, `Reserve the ${what} reservation`);

    return reservationId;
  }

  async function confirmed(what) {
    const reservationId = await reserved(what);
    await act('/confirm', { reservationId }, `Confirm the ${what} reservation`);

    return reservationId;
  }

  const current = await found('Current');
  const kinds = [
    {
      what: 'waiting',
      exists: (await found('Waiting')).some(
        ({ status, confirmBy }) => status === 'Pending' && Date.parse(confirmBy) > Date.now()),
      make: () => reserved('waiting'),
    },
    {
      what: 'confirmed',
      exists: current.some(({ status, proposal }) => status === 'Confirmed' && !proposal),
      make: () => confirmed('confirmed'),
    },
    {
      what: 'confirmed with a proposal',
      exists: current.some(({ status, proposal }) => status === 'Confirmed' && proposal),
      make: async () => {
        const reservationId = await confirmed('confirmed with a proposal');
        const answer = await onFreeDays((_, start, end) =>
          change('/change-period', { reservationId, start, end }));
        succeeded(answer, 'Propose another period');
      },
    },
    {
      what: 'cancelled',
      exists: (await found('Past')).some(({ status }) => status === 'Cancelled'),
      make: async () => {
        const reservationId = await reserved('cancelled');
        await act('/cancel', { reservationId }, 'Cancel the reservation');
      },
    },
  ];

  for (const { what, exists, make } of kinds) {
    if (!exists) await make();
    console.log(`Reservation, ${what}: ${exists ? 'exists already' : 'made'}`);
  }
}

if (setup === 'token') {
  console.log(await signedIn(user, user === 'admin' ? ADMIN_PASSWORD : PASSWORD));
  process.exit(0);
}

const admin = await signedIn('admin', ADMIN_PASSWORD);
const accounts = succeeded(await api(`${IDENTITY}/api/iam/accounts?take=500`, admin), 'List accounts');
const known = new Set(accounts.map(({ userName }) => userName));
for (const { name, roles } of users) {
  if (!known.has(name)) {
    // The account id is the name: the local roles of the services are assigned to it.
    const account = { accountId: name, userName: name, email: emailOf(name) };
    const before = (await newestMail(account.email))?.ID;
    succeeded(await api(`${IDENTITY}/api/iam/accounts`, admin, account), `Create the account ${name}`);
    await setPassword(name, PASSWORD, before); // from the invitation
  }
  if (setup === 'monolith') {
    // Embedded IAM: the roles are in the database of the monolith. The services have theirs in their settings.
    const { assignments } = succeeded(await api(`${MONOLITH}/api/iam/access?kind=user&id=${name}`, admin), `Access of ${name}`);
    for (const [role, hotel] of roles) {
      const assigned = assignments.some(({ roleId, scope }) =>
        roleId === role && (scope.dimensions.hotel?.unrestricted || scope.dimensions.hotel?.values.includes(hotel)));
      if (!assigned) {
        const scope = { dimensions: { hotel: { values: [hotel], unrestricted: false } } };
        const assignment = { subject: { kind: 'user', id: name }, roleId: role, scope };
        succeeded(await api(`${MONOLITH}/api/iam/assignments`, admin, assignment), `Assign ${role} to ${name}`);
      }
    }
  }
  console.log(`${name}: ${roles.map(([role, hotel]) => `${role} of hotel ${hotel.slice(-1).toUpperCase()}`).join(', ')}`);
}

// The token of `ROOMS_TOKEN` is for RoomManagement only, and the script then does no more than register the rooms with it.
if (!process.env.ROOMS_TOKEN) {
  for (const { manager, ...hotel } of hotels) {
    const answer = await api(`${ROOMS}/api/room-management/hotels`, await signedIn(manager, PASSWORD), {
      operationId: operationId(),
      ...hotel,
    });
    // The name is given once. One that somebody changed stays.
    if (answer.status === 409 && answer.text.includes('hotel.already-added')) {
      console.log(`${hotel.name}: has a name already`);
    } else {
      succeeded(answer, `Name ${hotel.name}`);
      console.log(`${hotel.name}: named`);
    }
  }
}

for (const { manager, ...room } of rooms) {
  const token = process.env.ROOMS_TOKEN || (await signedIn(manager, PASSWORD));
  const answer = await api(`${ROOMS}/api/room-management/rooms`, token, { operationId: operationId(), ...room });
  if (answer.status === 409 && answer.text.includes('room.already-registered')) {
    console.log(`Room ${room.name}: exists already`);
  } else {
    succeeded(answer, `Register the room ${room.name}`);
    console.log(`Room ${room.name}: registered (${room.roomId})`);
  }
}
if (process.env.ROOMS_TOKEN) {
  console.log('With ROOMS_TOKEN the script leaves out the names of the hotels and the reservations.');
} else {
  await reserve();
}
console.log(`The password of the demo users is ${PASSWORD}.`);
