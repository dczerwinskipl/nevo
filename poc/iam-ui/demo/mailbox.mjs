// The test mailbox (Mailpit) as its user reads it, for scripts and end-to-end tests.
const MAILBOX = process.env.POC_MAILBOX ?? 'http://localhost:8025';

const get = async (path) => {
  const response = await fetch(MAILBOX + path);
  if (!response.ok) throw new Error(`Mailbox ${path}: ${response.status}`);

  return response.json();
};

const newest = async (email) => (await get(`/api/v1/search?limit=1&query=${encodeURIComponent(`to:"${email}"`)}`)).messages[0]?.ID;

/**
 * The link of the next message to `email`. Call it before the step that sends the message, so that an older one is not taken for it:
 *
 *     const link = await nextLink('anna@example.test');
 *     await createAnna();
 *     await page.goto(await link());
 */
export async function nextLink(email) {
  const before = await newest(email);

  return async () => {
    for (let attempt = 0; attempt < 40; attempt++) {
      const id = await newest(email);
      if (id && id !== before) {
        const link = /https?:\/\/\S+/.exec((await get(`/api/v1/message/${id}`)).Text)?.[0];
        if (!link) throw new Error(`The message to ${email} has no link.`);

        return link;
      }
      await new Promise((resolve) => setTimeout(resolve, 250));
    }
    throw new Error(`No message to ${email}.`);
  };
}
