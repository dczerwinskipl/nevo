/** What the host of the console says about IAM, in `config.json` next to the page. */
export interface Config {
  authority: string;
  /** The console itself, as IAM knows it. */
  clientId: string;
}

let config: Config | undefined;

/** Once, before anything else: without it the console does not know where IAM is. */
export async function loadConfig(): Promise<void> {
  const response = await fetch(new URL('config.json', document.baseURI));
  if (!response.ok) {
    throw new Error(`The configuration of the console is not available (${response.status}).`);
  }
  const { authority, clientId } = (await response.json()) as { authority?: string | null; clientId: string };
  config = {
    // Absent when the identity host itself serves the console.
    authority: (authority ?? location.origin).replace(/\/$/, ''),
    clientId,
  };
}

export function currentConfig(): Config {
  if (!config) {
    throw new Error('The configuration is not loaded.');
  }

  return config;
}
