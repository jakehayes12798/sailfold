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
import { Gateway, SessionError, UnlockError } from "./gateway";
import {
  hasUnlock,
  matchesUnlock,
  storeUnlock,
  unlockSupported,
} from "./preferences";
import { session } from "./session";

type Config = {
  domain: string;
  clientId: string;
  audience: string;
  origin: string;
  customScheme: string;
};
function isConfig(value: unknown): value is Config {
  if (!value || typeof value !== "object") return false;
  const config = value as Partial<Config>;
  return [
    config.domain,
    config.clientId,
    config.audience,
    config.origin,
    config.customScheme,
  ].every((field) => typeof field === "string" && field.trim().length > 0);
}

function createClient(config: Config) {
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
              "GuardianEye-Platform": Platform.OS,
            },
          }),
        expired,
      ),
  };
}
// Expo's public manifest can represent the unset gateway entry as an empty object.
const config: unknown = Constants.expoConfig?.extra?.gateway;
export const client = isConfig(config) ? createClient(config) : null;
