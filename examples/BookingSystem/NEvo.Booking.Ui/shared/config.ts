/** What the host of the page says about sign-in, in `config.json` next to it. */
export interface Config {
  /** The identity host. */
  authority: string;
  /** This application, as the identity host knows it. */
  clientId: string;
}

let config: Config | undefined;

/** Once, before anything else: without it the application does not know where to sign in. */
export async function loadConfig(): Promise<void> {
  const response = await fetch(new URL('config.json', document.baseURI));
  if (!response.ok) {
    throw new Error(`The configuration of the application is not available (${response.status}).`);
  }
  const { authority, clientId } = (await response.json()) as Config;
  config = { authority: authority.replace(/\/$/, ''), clientId };
}

export function currentConfig(): Config {
  if (!config) {
    throw new Error('The configuration is not loaded.');
  }

  return config;
}
