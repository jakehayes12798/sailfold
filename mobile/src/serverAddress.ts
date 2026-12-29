import { GatewayError } from "./gateway.ts";

/** The public connection details the app signs in and talks with. */
export type Connection = {
  domain: string;
  clientId: string;
  audience: string;
  origin: string;
  customScheme: string;
};

/** Where the member's own server address is kept. `null` means none was chosen. */
export type AddressStore = {
  read(): string | null;
  write(address: string): Promise<void>;
};

type Fetcher = (
  url: string,
  options: { signal: AbortSignal },
) => Promise<{ ok: boolean; status: number; json(): Promise<unknown> }>;

const example = "Enter it like https://host.example.ts.net.";

/** The typed address as a canonical HTTPS origin, or an error that says why it was rejected. */
export function parseAddress(input: string): string {
  let text = input.trim().replace(/\/+$/, "").toLowerCase();
  if (!text) throw new GatewayError(`No server address was entered. ${example}`);
  if (!text.includes("://")) text = "https://" + text;
  if (!text.startsWith("https://"))
    throw new GatewayError(
      `The address must start with https://, so your sign-in is encrypted. ${example}`,
    );
  const rest = text.slice("https://".length);
  if (rest.includes("@"))
    throw new GatewayError(
      `The address holds a user name or password. Remove it. ${example}`,
    );
  if (/[/?#]/.test(rest))
    throw new GatewayError(
      `The address has a path or query after the host. Leave it off. ${example}`,
    );
  const parts = /^([a-z0-9-]+(?:\.[a-z0-9-]+)*)(?::([0-9]{1,5}))?$/.exec(rest);
  const port = parts?.[2] === undefined ? 443 : Number(parts[2]);
  if (!parts || port < 1 || port > 65535)
    throw new GatewayError(`"${input.trim()}" is not a server address. ${example}`);
  const host = parts[1]!;
  if (host === "localhost" || host.endsWith(".localhost") || /^127\./.test(host))
    throw new GatewayError(
      `That address means this phone itself, not your home server. ${example}`,
    );
  return "https://" + host + (port === 443 ? "" : ":" + port);
}

/**
 * Whether the app may move to another address: only when the build's audience is its own
 * `<address>/mcp`, so that each sign-in token is tied to the address it is sent to.
 */
export function addressCanChange(built: Connection): boolean {
  return built.audience === built.origin + "/mcp";
}

/**
 * The built connection moved to another address, with the audience following it.
 *
 * @throws GatewayError when the build's audience is a fixed identifier and the address differs.
 */
export function connectionAt(built: Connection, origin: string): Connection {
  if (origin === built.origin) return built;
  if (!addressCanChange(built))
    throw new GatewayError(
      `This app was built for ${built.origin} with an API identifier that is not tied to the address, so it cannot use ${origin}. Ask the person who builds the app for one with GATEWAY_ORIGIN set to the new address.`,
    );
  return { ...built, origin, audience: origin + "/mcp" };
}

/** The connection to start with: the saved address when there is a usable one, else the built one. */
export function savedConnection(
  built: Connection,
  store: AddressStore,
  failed: (error: unknown) => void,
): Connection {
  try {
    const saved = store.read();
    return saved ? connectionAt(built, parseAddress(saved)) : built;
  } catch (error) {
    failed(error);
    return built;
  }
}

/**
 * Confirms that a Sailfold server answers at the address, under that address, with this household's
 * sign-in provider. Reads only the server's public sign-in description.
 */
export async function checkServer(
  connection: Connection,
  fetcher: Fetcher,
  timeoutMs = 10_000,
) {
  const { origin, domain } = connection;
  const abort = new AbortController();
  // The request is for a public page and carries no token, so its error is safe to show and log.
  const failure = (stage: "connect" | "read", error: unknown) => {
    const cause = (error instanceof Error ? `${error.name}: ${error.message}` : String(error))
      .replace(/\s+/g, " ")
      .slice(0, 200);
    console.warn("Sailfold server address diagnostic", { operation: stage, cause });
    if (abort.signal.aborted)
      return new GatewayError(
        `${origin} did not answer within ${timeoutMs / 1000} seconds. Check your connection and that the home server is on, then try again.`,
      );
    return new GatewayError(
      stage === "connect"
        ? `Could not connect to ${origin} (${cause}). Check the spelling, your connection and the server’s certificate, then try again.`
        : `${origin} answered, but not with a Sailfold sign-in description (${cause}). Check the address, or ask the person who manages the server to check it.`,
    );
  };
  const timer = setTimeout(() => abort.abort(), timeoutMs);
  let body: unknown;
  try {
    let response: Awaited<ReturnType<Fetcher>>;
    try {
      response = await fetcher(
        origin + "/.well-known/oauth-protected-resource/mcp",
        { signal: abort.signal },
      );
    } catch (error) {
      throw failure("connect", error);
    }
    if (!response.ok)
      throw new GatewayError(
        `${origin} answered with status ${response.status}, so it is not a Sailfold server. Check the address.`,
      );
    try {
      body = await response.json();
    } catch (error) {
      throw failure("read", error);
    }
  } finally {
    clearTimeout(timer);
  }
  const { resource, authorization_servers: servers } = (body ?? {}) as {
    resource?: unknown;
    authorization_servers?: unknown;
  };
  if (typeof resource !== "string" || resource.toLowerCase() !== origin + "/mcp")
    throw new GatewayError(
      `The server at ${origin} does not say this is its address. Ask the person who manages it for its current address.`,
    );
  if (
    !Array.isArray(servers) ||
    !servers.some(
      (value) =>
        typeof value === "string" &&
        value.replace(/\/+$/, "").toLowerCase() === "https://" + domain,
    )
  )
    throw new GatewayError(
      `The server at ${origin} uses a different sign-in provider than this app. It is not your household’s server, or this build is for another one.`,
    );
}

/**
 * Moves the app to another server address: checks it, ends the old sign-in, then saves it.
 * A rejected address changes nothing.
 */
export async function switchServer(options: {
  built: Connection;
  current: Connection;
  input: string;
  store: AddressStore;
  fetcher: Fetcher;
  signOut: () => Promise<void>;
}): Promise<Connection> {
  const { built, current, input, store, fetcher, signOut } = options;
  const origin = parseAddress(input);
  if (origin === current.origin)
    throw new GatewayError(`The app already uses ${origin}. Nothing changed.`);
  const next = connectionAt(built, origin);
  await checkServer(next, fetcher);
  // First, so a sign-in for one address is never offered to another.
  await signOut();
  try {
    await store.write(origin);
  } catch (error) {
    const cause = error instanceof Error ? error.message : String(error);
    console.warn("Sailfold server address diagnostic", { operation: "save", cause });
    throw new GatewayError(
      `You are signed out, but the new address could not be saved (${cause}). Check device storage, then enter it again.`,
    );
  }
  return next;
}
