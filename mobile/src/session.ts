import { GatewayError, SessionError, UnlockError } from "./gateway.ts";
import type {
  Credentials,
  CredentialsManager,
  WebAuthProvider,
} from "react-native-auth0";

export class SignInCancelled extends GatewayError {}

export type SessionDiagnostic = {
  stage: "authorize" | "secure_store" | "unlock";
  code: string;
};
type DiagnosticSink = (diagnostic: SessionDiagnostic) => void;

export function safeErrorCode(error: unknown): string {
  if (!error || typeof error !== "object" || !("code" in error))
    return "unclassified";
  const code = error.code;
  return typeof code === "string" && /^[A-Za-z0-9_.-]{1,64}$/.test(code)
    ? code
    : "unclassified";
}

/** What a member needs to restore a stored session behind the device's screen lock. */
export type Unlock = {
  /** A credentials manager that asks for the device unlock. Created on first use. */
  manager: () => CredentialsManager;
  preference: {
    isSet(): Promise<boolean>;
    matches(member: string): Promise<boolean>;
    save(member: string | null): Promise<void>;
  };
  identify(credentials: Credentials): string;
};

// Credential manager errors after which only a new sign-in helps.
const endedTypes = [
  "NO_CREDENTIALS",
  "NO_REFRESH_TOKEN",
  "INVALID_CREDENTIALS",
  "RENEW_FAILED",
  "SESSION_EXPIRED",
];

export function session(
  manager: CredentialsManager,
  browser: WebAuthProvider,
  audience: string,
  customScheme: string,
  onDiagnostic: DiagnosticSink = () => {},
  unlock?: Unlock,
) {
  // The manager that reads credentials: the plain one, or the one that asks for the device unlock.
  let active = manager;
  let renewal: Promise<Credentials> | undefined;
  let signedOut = false;
  function report(stage: SessionDiagnostic["stage"], error: unknown) {
    const diagnostic = { stage, code: safeErrorCode(error) };
    try {
      onDiagnostic(diagnostic);
    } catch {
      /* Diagnostics never break authentication. */
    }
    return diagnostic.code;
  }
  async function clear() {
    signedOut = true;
    await renewal?.catch(() => {});
    try {
      await manager.clearCredentials();
    } catch {
      throw new GatewayError(
        "Secure storage could not clear the session. Clear the app’s storage before sharing this phone.",
      );
    }
  }
  function renew() {
    const reader = active;
    renewal ??= reader
      .getCredentials(undefined, 60)
      .catch((error: unknown) => {
        if (reader !== manager) {
          // A cancelled prompt or a dropped network must not end a stored session.
          const type = (error as { type?: unknown } | null)?.type;
          if (type === "BIOMETRICS_FAILED") {
            report("unlock", error);
            throw new UnlockError();
          }
          if (type === "NO_NETWORK")
            throw new GatewayError(
              "Sailfold could not renew your session because Auth0 was unreachable. Check your connection and unlock again.",
            );
        }
        throw new SessionError();
      })
      .finally(() => {
        renewal = undefined;
      });
    return renewal;
  }
  // Whether the stored session can no longer be used. A network or other passing failure is not that.
  async function ended() {
    try {
      if (!(await manager.hasValidCredentials())) return true;
      // Reading a session kept behind the device unlock is left to the unlock itself.
      if (await unlock?.preference.isSet()) return false;
    } catch (error) {
      report("secure_store", error);
      return false;
    }
    let rejected = false;
    // Held as the renewal, so that a sign-in waits for it before clearing the store.
    renewal ??= manager
      .getCredentials(undefined, 60)
      .catch((error: unknown) => {
        const type = (error as { type?: unknown } | null)?.type;
        rejected = endedTypes.includes(type as string);
        throw new SessionError();
      })
      .finally(() => {
        renewal = undefined;
      });
    await renewal.catch(() => {});
    return rejected;
  }
  async function readBehindUnlock() {
    if (!unlock) throw new SessionError();
    // Touching the plain manager first makes the SDK rebuild the locked one for the current
    // Android activity, so it always prompts and survives activity recreation.
    await manager.hasValidCredentials();
    // A read already in flight never prompted, so it must not stand in for the unlock.
    while (renewal) await renewal.catch(() => {});
    active = unlock.manager();
    return renew();
  }
  async function forgetUnlock() {
    active = manager;
    try {
      await unlock?.preference.save(null);
    } catch (error) {
      const code = report("unlock", error);
      throw new GatewayError(
        `The device unlock setting could not be removed (${code}). Check device storage, then try again.`,
      );
    }
  }
  // After a browser sign-in, keep the option only for the same member on a phone that can unlock.
  async function keepUnlockFor(credentials: Credentials) {
    if (!unlock) return;
    try {
      if (!(await unlock.preference.isSet())) return;
      if (await unlock.preference.matches(unlock.identify(credentials))) {
        await readBehindUnlock();
        return;
      }
    } catch (error) {
      report("unlock", error);
    }
    await forgetUnlock();
  }
  return {
    unlockSupported: !!unlock,
    ended,
    /** Whether a stored session is waiting for the device unlock. */
    async restorable() {
      if (!unlock) return false;
      try {
        return (
          (await unlock.preference.isSet()) &&
          (await manager.hasValidCredentials())
        );
      } catch (error) {
        report("unlock", error);
        return false;
      }
    },
    /** Restores the stored session once the device unlock succeeds. */
    async restore() {
      const credentials = await readBehindUnlock();
      if (!(await unlock!.preference.matches(unlock!.identify(credentials))))
        throw new SessionError();
      signedOut = false;
    },
    async unlockEnabled(member: string) {
      return (await unlock?.preference.matches(member)) === true;
    },
    /** Saves the option only after the device unlock has worked once. */
    async enableUnlock(member: string) {
      try {
        const credentials = await readBehindUnlock();
        if (unlock!.identify(credentials) !== member) throw new SessionError();
        await unlock!.preference.save(member);
      } catch (error) {
        active = manager;
        throw error;
      }
    },
    disableUnlock: forgetUnlock,
    async login() {
      active = manager;
      await clear();
      let credentials;
      try {
        credentials = await browser.authorize(
          {
            audience,
            scope: "openid offline_access guardianeye:read guardianeye:write",
            additionalParameters: { prompt: "login" },
          },
          { customScheme },
        );
      } catch (error) {
        const code = report("authorize", error);
        if (code === "a0.session.user_cancelled")
          throw new SignInCancelled(
            "Sign-in was cancelled. Retry when you are ready.",
          );
        throw new GatewayError(
          `Auth0 sign-in failed (${code}). Check the native callback URL, tenant domain, API audience and granted permissions; ask an administrator to inspect the device diagnostic.`,
        );
      }
      try {
        await manager.saveCredentials(credentials);
        signedOut = false;
      } catch (error) {
        const code = report("secure_store", error);
        throw new GatewayError(
          `Auth0 sign-in succeeded, but secure credential storage failed (${code}). Check device storage and lock-screen settings; do not hand off this device until its app credentials are cleared.`,
        );
      }
      await keepUnlockFor(credentials);
    },
    async credentials() {
      if (signedOut) throw new SessionError();
      return renew();
    },
    clear,
    async logout() {
      await clear();
      try {
        await browser.clearSession({}, { customScheme });
      } catch {
        throw new GatewayError(
          "Local data cleared. Browser sign-out did not finish. Close the Auth0 browser session before switching accounts.",
        );
      } finally {
        await forgetUnlock();
      }
    },
  };
}
