import { Platform } from "react-native";
import { requireOptionalNativeModule } from "expo";
import Auth0, {
  BiometricPolicy,
  LocalAuthenticationLevel,
  parseIdToken,
  type CredentialsManager,
} from "react-native-auth0";
import Constants from "expo-constants";
import { fetch } from "expo/fetch";
import { File, Paths } from "expo-file-system";
import { Gateway, SessionError, UnlockError } from "./gateway";
import {
  hasUnlock,
  matchesUnlock,
  storeUnlock,
  unlockSupported,
} from "./preferences";
import { safeErrorCode, session } from "./session";
import {
  type AddressStore,
  type Connection,
  addressCanChange,
  savedConnection,
  switchServer,
} from "./serverAddress";
import { pushDevice } from "./push";
import { disablePush } from "./pushState";

function isConfig(value: unknown): value is Connection {
  if (!value || typeof value !== "object") return false;
  const config = value as Partial<Connection>;
  return [
    config.domain,
    config.clientId,
    config.audience,
    config.origin,
    config.customScheme,
  ].every((field) => typeof field === "string" && field.trim().length > 0);
}

function createClient(config: Connection) {
  const auth = new Auth0({ domain: config.domain, clientId: config.clientId });
  const appLinks =
    Platform.OS === "android" &&
    requireOptionalNativeModule<{ usesAuth0AppLinks?: boolean }>(
      "SailfoldCapabilities",
    )?.usesAuth0AppLinks === true;
  function subject(idToken: string) {
    try {
      const sub = parseIdToken(idToken).sub;
      if (typeof sub === "string" && sub.length > 0)
        return JSON.stringify([config.domain, sub]);
    } catch {}
    throw new SessionError();
  }
  let locked: CredentialsManager | undefined;
  function lockedManager() {
    locked ??= new Auth0({
      domain: config.domain,
      clientId: config.clientId,
      localAuthenticationOptions: {
        title: "Unlock Sailfold",
        deviceCredentialFallback: true,
        // Android 9 and 10 reject strong biometrics combined with the screen lock fallback.
        authenticationLevel:
          Platform.Version === 28 || Platform.Version === 29
            ? LocalAuthenticationLevel.weak
            : LocalAuthenticationLevel.strong,
        // One prompt per app launch, then again after an hour. The default prompts on every read.
        biometricPolicy: BiometricPolicy.appLifecycle,
        biometricTimeout: 3600,
      },
    }).credentialsManager;
    return locked;
  }
  const account = session(
    auth.credentialsManager,
    auth.webAuth,
    config.audience,
    appLinks ? "https" : config.customScheme,
    (diagnostic) => console.warn("Sailfold Auth0 diagnostic", diagnostic),
    Platform.OS === "android" && unlockSupported
      ? {
          manager: lockedManager,
          preference: {
            isSet: hasUnlock,
            matches: matchesUnlock,
            save: storeUnlock,
          },
          identify: (credentials) => subject(credentials.idToken),
        }
      : undefined,
  );
  return {
    ...account,
    member: async () => subject((await account.credentials()).idToken),
    gateway: (
      expired: (reason: string) => void,
      member: string,
      lock: (reason: string) => void,
    ) =>
      new Gateway(
        config.origin,
        async () => {
          const credentials = await account.credentials().catch((error) => {
            if (error instanceof UnlockError) lock(error.message);
            throw error;
          });
          if (subject(credentials.idToken) !== member) throw new SessionError();
          return credentials.accessToken;
        },
        (url, options) =>
          fetch(url, {
            ...options,
            headers: {
              ...options.headers,
              "Sailfold-Platform": Platform.OS,
            },
          }),
        expired,
      ),
  };
}
// Expo's public manifest can represent the unset gateway entry as an empty object.
const config: unknown = Constants.expoConfig?.extra?.gateway;
const built = isConfig(config) ? config : null;

const addressFile = () => new File(Paths.document, "server-address.txt");
const store: AddressStore = {
  read: () => {
    const file = addressFile();
    return file.exists ? file.textSync() : null;
  },
  write: async (address) => {
    await addressFile().write(address);
  },
};
function diagnose(operation: string) {
  return (error: unknown) =>
    console.warn("Sailfold server address diagnostic", {
      operation,
      code: safeErrorCode(error),
    });
}

// Only Android lets a member move the app to another address without a new build, and only when the
// build's audience follows the address.
const movable = Platform.OS === "android" && !!built && addressCanChange(built);
let current =
  built && movable ? savedConnection(built, store, diagnose("load")) : built;
export let client = current ? createClient(current) : null;

/** The server address in use, and how to change it. `null` where the address is fixed by the build. */
export const server = movable
  ? {
      address: () => current!.origin,
      async change(input: string) {
        const account = client!;
        current = await switchServer({
          built: built!,
          current: current!,
          input,
          store,
          fetcher: fetch,
          signOut: async () => {
            await disablePush(undefined, pushDevice, diagnose("push"));
            await account.disableUnlock();
            await account.clear();
          },
        });
        client = createClient(current);
      },
    }
  : null;
