import React, { useEffect, useRef, useState } from "react";
import {
  ActivityIndicator,
  AppState,
  Platform,
  ScrollView,
  StatusBar,
  Text,
  useColorScheme,
  View,
} from "react-native";
import { useNetworkState } from "expo-network";
import { SafeAreaProvider, SafeAreaView } from "react-native-safe-area-context";
import { protect } from "./protection";
import { createCapturePreference, enforcePrivacy } from "./privacy";
import { AccessError, type Gateway, message, SessionError, UnlockError } from "./gateway";
import { useUnlockSettings } from "./unlockSettings";
import { safeErrorCode, SignInCancelled } from "./session";
import { client, server } from "./native";
import { ServerAddressForm } from "./ServerAddressForm";
import { chrome } from "./chrome";
import { AppearanceContext, darkAppearance, type Appearance } from "./appearance";
import { loadAppearance, storeAppearance } from "./preferences";
import { useCaptureSettings } from "./captureSettings";
import { Workspace } from "./Workspace";
import type { Navigation } from "./navigation";
import { RecordingInbox } from "./RecordingInbox";
import { recordingShares } from "./recordingShares";
import { shouldReconnectOnResume } from "./lifecycle";
import { Action, Label } from "./ui";
import { pushDevice } from "./push";
import { disablePush, retryWithdrawal } from "./pushState";
import { notificationRoute } from "./notificationRoute";
import { SigningOut } from "./SigningOut";
import { Lockup } from "./Mark";
import { type } from "./type";

type Stage =
  | "signed-out"
  | "browser"
  | "connecting"
  | "ready"
  | "connection-error"
  | "locked"
  | "expired"
  | "signing-out"
  | "sign-out-unconfirmed";
type Operation = "login" | "connect" | "logout" | "sign-out-device" | "unlock";
type WorkspaceSession = { gateway: Gateway; member: string; revision: number };
type AndroidCheckpoint = { member: string; navigation?: Navigation };

// Same JavaScript runtime only. A cold start requires sign-in, or the device unlock when the member chose it.
let androidCheckpoint: AndroidCheckpoint | undefined;
// A tapped notification, kept through sign-in and Activity recreation until a screen opens it.
let tappedRoute: string | undefined;

// The member whose session this process last held. Shared audio drafts are theirs, not the next person's.
let draftOwner: string | undefined;

async function discardDrafts() {
  try {
    await recordingShares?.clear();
    // Kept after a failure, so the next member to sign in tries again.
    draftOwner = undefined;
    return true;
  } catch (error) {
    console.warn("Sailfold recording share diagnostic", { operation: "clear", code: safeErrorCode(error) });
    return false;
  }
}

// Withdrawing the push token needs the network, so a new sign-in waits only this long for it.
const cleanupWaitMs = 5000;

async function briefly(work: Promise<unknown> | undefined) {
  let timer: ReturnType<typeof setTimeout> | undefined;
  await Promise.race([work, new Promise((done) => { timer = setTimeout(done, cleanupWaitMs); })]);
  clearTimeout(timer);
}

/** Removes what a rejected or expired session would leave behind: drafts and push delivery. */
function leaveSession() {
  return Promise.all([
    discardDrafts(),
    // The session is already rejected, so only this phone's push token can be withdrawn.
    disablePush(undefined, pushDevice, pushFailed("expired")),
  ]);
}

function pushFailed(operation: string) {
  return (error: unknown) =>
    console.warn("Sailfold push diagnostic", { operation, code: safeErrorCode(error) });
}

// Step durations only, so a slow sign-out can be traced in the device log.
async function timed<T>(step: string, work: () => Promise<T>): Promise<T> {
  const started = Date.now();
  try {
    return await work();
  } finally {
    console.info("Sailfold sign-out timing", { step, ms: Date.now() - started });
  }
}

export default function App() {
  const [privacy, setPrivacy] = useState<"checking" | "ready" | "blocked">(
    "checking",
  );
  useEffect(() => {
    let active = true;
    void enforcePrivacy(protect).then((state) => {
      if (active) setPrivacy(state);
    });
    return () => {
      active = false;
    };
  }, []);

  const [setCaptureAllowed] = useState(() => createCapturePreference(protect));
  const [capture, setCapture] = useState({ allowed: false, busy: false, error: "" });
  const captureRequested = useRef(false);
  const captureSequence = useRef(0);

  async function applyCapture(allow: boolean) {
    captureRequested.current = allow;
    const sequence = ++captureSequence.current;
    setCapture((previous) => ({ ...previous, busy: true, error: "" }));
    const result = await setCaptureAllowed(allow);
    if (!result.safe) setPrivacy("blocked");
    if (sequence !== captureSequence.current) return;
    captureRequested.current = result.allowed;
    setCapture({ allowed: result.allowed, busy: false, error: result.error ?? "" });
  }

  const [appearance, setAppearance] = useState<Appearance>("system");
  const [appearanceBusy, setAppearanceBusy] = useState(true);
  const [appearanceError, setAppearanceError] = useState("");
  const savingAppearance = useRef(false);

  useEffect(() => {
    let mounted = true;
    void loadAppearance()
      .then((value) => {
        if (mounted) setAppearance(value);
      })
      .catch((error) => {
        if (!mounted) return;
        console.warn("Sailfold appearance preference diagnostic", { operation: "load", code: safeErrorCode(error) });
        setAppearanceError("Sailfold couldn’t load your saved appearance. Select an option to save it again.");
      })
      .finally(() => {
        if (mounted) setAppearanceBusy(false);
      });
    return () => {
      mounted = false;
    };
  }, []);

  async function chooseAppearance(value: Appearance) {
    if (appearanceBusy || savingAppearance.current) return;
    savingAppearance.current = true;
    setAppearanceBusy(true);
    setAppearanceError("");
    try {
      await storeAppearance(value);
      setAppearance(value);
    } catch (error) {
      console.warn("Sailfold appearance preference diagnostic", { operation: "save", code: safeErrorCode(error) });
      setAppearanceError("Sailfold couldn’t save the appearance setting. Update the app or check device storage, then try again.");
    } finally {
      savingAppearance.current = false;
      setAppearanceBusy(false);
    }
  }

  const [notification, setNotification] = useState(tappedRoute);
  useEffect(
    () =>
      pushDevice?.onTap((path) => {
        const route = notificationRoute(path);
        if (!route) return;
        tappedRoute = route;
        setNotification(route);
      }),
    [],
  );
  function clearNotification() {
    tappedRoute = undefined;
    setNotification(undefined);
  }

  const network = useNetworkState();
  const offline =
    network.isConnected === false || network.isInternetReachable === false;
  const [active, setActive] = useState(AppState.currentState === "active");
  const [stage, setStage] = useState<Stage>("signed-out");
  const [workspace, setWorkspace] = useState<WorkspaceSession>();
  const [notice, setNotice] = useState("");
  const [diagnostic, setDiagnostic] = useState("");
  const [details, setDetails] = useState(false);
  const android = Platform.OS === "android";
  const reopening = useRef(android ? androidCheckpoint : undefined);
  const navigation = useRef(reopening.current?.navigation);
  const authenticated = useRef(!!reopening.current);
  const needsValidation = useRef(!!reopening.current);
  const mounted = useRef(false);
  const current = useRef<Gateway | undefined>(undefined);
  const previous = useRef<WorkspaceSession | undefined>(undefined);
  const running = useRef(false);
  const offlineRef = useRef(offline);
  const runRef = useRef<(operation: Operation) => Promise<void>>(
    async () => {},
  );
  offlineRef.current = offline;
  // Set from the moment sign-out starts, so a resume can't reconnect over it.
  const leaving = useRef(false);
  const revocation = useRef<(() => Promise<void>) | undefined>(undefined);
  // A sign-in waits for this, so late cleanup cannot undo the new session's push registration.
  const cleanup = useRef<Promise<unknown> | undefined>(undefined);
  const [signOutError, setSignOutError] = useState("");
  if (offline && authenticated.current) needsValidation.current = true;

  function discard() {
    if (captureRequested.current) void applyCapture(false);
    current.current?.close();
    current.current = undefined;
    previous.current = undefined;
    reopening.current = undefined;
    navigation.current = undefined;
    if (android) androidCheckpoint = undefined;
    setWorkspace(undefined);
  }

  function rememberNavigation(state: Navigation) {
    const member = previous.current?.member;
    if (!android || !mounted.current || !authenticated.current || !member)
      return;
    navigation.current = state;
    androidCheckpoint = { member, navigation: state };
  }

  useEffect(() => {
    mounted.current = true;
    let last = AppState.currentState ?? "unknown";
    const listener = AppState.addEventListener("change", (state) => {
      const resumed = shouldReconnectOnResume(
        last,
        state,
        authenticated.current,
      );
      last = state;
      if (state !== "active") {
        if (captureRequested.current) void applyCapture(false);
        if (authenticated.current) needsValidation.current = true;
      }
      setActive(state === "active");
      if (resumed && needsValidation.current && !offlineRef.current)
        void runRef.current("connect");
    });
    return () => {
      mounted.current = false;
      listener.remove();
      current.current?.close();
      current.current = undefined;
    };
  }, []);

  // A cold start restores a stored session only for a member who turned on device unlock.
  const [restore, setRestore] = useState(false);
  useEffect(() => {
    if (authenticated.current) return;
    void client?.restorable?.().then((yes) => {
      if (yes && mounted.current) setRestore(true);
    });
  }, []);

  useEffect(() => {
    if (!restore || privacy !== "ready" || !active || offline) return;
    setRestore(false);
    if (!authenticated.current) void runRef.current("unlock");
  }, [restore, active, offline, privacy]);

  useEffect(() => {
    if (
      privacy === "ready" &&
      active &&
      !offline &&
      needsValidation.current &&
      authenticated.current
    )
      void runRef.current("connect");
  }, [active, offline, privacy]);

  // While signed out: retries a failed withdrawal, and withdraws push for a session that ended
  // while the app was closed. Shared audio is left for whoever is about to sign in.
  const signedOutAccount = client;
  useEffect(() => {
    if (privacy !== "ready" || offline || authenticated.current) return;
    let current = true;
    async function withdrawStale() {
      await retryWithdrawal(pushDevice, pushFailed("retry"));
      if (!current || authenticated.current || running.current) return;
      if (!(await signedOutAccount?.ended?.())) return;
      if (current && signedOutAccount === client && !authenticated.current && !running.current)
        await disablePush(undefined, pushDevice, pushFailed("ended"));
    }
    cleanup.current = Promise.all([cleanup.current, withdrawStale().catch(pushFailed("ended"))]);
    return () => { current = false; };
  }, [privacy, offline, signedOutAccount]);

  // Hide household data while keeping the stored session for another unlock attempt.
  function lock(reason: string) {
    authenticated.current = false;
    needsValidation.current = false;
    // A lock ends any sign-out in progress, so a later resume can reconnect.
    leaving.current = false;
    revocation.current = undefined;
    discard();
    setDiagnostic(reason);
    setStage("locked");
  }

  // A new address starts from the sign-in screen: nothing from the old one stays on screen.
  async function changeServer(input: string) {
    if (!server || running.current) return;
    running.current = true;
    try {
      await server.change(input);
      await discardDrafts();
      if (!mounted.current) return;
      authenticated.current = false;
      needsValidation.current = false;
      leaving.current = false;
      revocation.current = undefined;
      clearNotification();
      setRestore(false);
      discard();
      setDiagnostic("");
      setDetails(false);
      setNotice("Server address changed. Sign in to your household.");
      setStage("signed-out");
    } finally {
      running.current = false;
    }
  }

  async function run(operation: Operation) {
    const account = client;
    if (!account || !mounted.current || privacy !== "ready" || running.current)
      return;
    if (operation === "connect" && leaving.current) return;
    running.current = true;
    setNotice("");
    setDiagnostic("");
    setDetails(false);
    try {
      if (operation === "logout" || operation === "sign-out-device") {
        leaving.current = true;
        clearNotification();
        setSignOutError("");
        setStage("signing-out");
        const revoke = revocation.current;
        const revoked = operation === "sign-out-device" && !!revoke;
        if (revoked) {
          try {
            await timed("revoke-session", revoke);
          } catch (error) {
            // A rejected session has already moved to the sign-in screen.
            if (!mounted.current || !current.current) return;
            setSignOutError(message(error));
            setStage("sign-out-unconfirmed");
            return;
          }
          if (!mounted.current) return;
        }
        revocation.current = undefined;
        authenticated.current = false;
        needsValidation.current = false;
        // Detached first, so a rejected request below can't replace the sign-out screen.
        const leavingGateway = current.current;
        current.current = undefined;
        // A revoked session is rejected and no longer receives push, so skip the server call.
        await timed("disable-push", () =>
          disablePush(revoked ? undefined : leavingGateway, pushDevice, (error) =>
            console.warn("Sailfold push diagnostic", {
              operation: "sign-out",
              code: safeErrorCode(error),
            }),
          ),
        );
        leavingGateway?.close();
        discard();
        await discardDrafts();
        await timed("end-session", () => account.logout());
        leaving.current = false;
        if (mounted.current) setStage("signed-out");
        return;
      }
      if (operation === "login" || operation === "unlock")
        await briefly(Promise.all([cleanup.current, retryWithdrawal(pushDevice, pushFailed("retry"))]));
      if (operation === "unlock") {
        discard();
        setStage("connecting");
        await account.restore();
        if (!mounted.current) return;
        authenticated.current = true;
      }
      if (operation === "login") {
        setRestore(false);
        discard();
        authenticated.current = false;
        setStage("browser");
        await account.login();
        if (!mounted.current) return;
        authenticated.current = true;
      }
      if (!authenticated.current) return;
      needsValidation.current = true;
      setStage("connecting");

      const member = await account.member();
      if (!mounted.current) return;
      if (reopening.current && reopening.current.member !== member)
        throw new SessionError();
      if (previous.current && previous.current.member !== member) discard();
      if (draftOwner !== undefined && draftOwner !== member && !(await discardDrafts())) {
        setNotice(
          "Sailfold couldn’t remove the audio another member shared to this phone, so it did not open your household. Try connecting again, or close Sailfold completely and sign in again.",
        );
        setStage("connection-error");
        return;
      }
      draftOwner ??= member;
      if (!mounted.current) return;
      const gateway: Gateway =
        current.current ??
        account.gateway((reason) => {
          if (!mounted.current || current.current !== gateway) return;
          authenticated.current = false;
          needsValidation.current = false;
          leaving.current = false;
          discard();
          setDiagnostic(reason);
          setStage("expired");
          cleanup.current = leaveSession();
          void account.clear().catch((error) => setDiagnostic(message(error)));
        }, member, (reason) => {
          if (mounted.current && current.current === gateway) lock(reason);
        });
      current.current = gateway;
      await gateway.connect();
      if (!mounted.current || current.current !== gateway) return;
      const next = {
        gateway,
        member,
        revision: (previous.current?.revision ?? -1) + 1,
      };
      previous.current = next;
      reopening.current = undefined;
      if (android)
        androidCheckpoint = { member, navigation: navigation.current };
      needsValidation.current = offlineRef.current;
      setWorkspace(next);
      setStage("ready");
    } catch (error) {
      if (!mounted.current) return;
      leaving.current = false;
      setDiagnostic(error instanceof SignInCancelled ? "" : message(error));
      if (error instanceof UnlockError) {
        lock(error.message);
      } else if (error instanceof SessionError) {
        const shouldClear = authenticated.current || operation === "unlock";
        authenticated.current = false;
        needsValidation.current = false;
        discard();
        setStage("expired");
        if (shouldClear) {
          cleanup.current = leaveSession();
          void account
            .clear()
            .catch((reason) => setDiagnostic(message(reason)));
        }
      } else if (authenticated.current) {
        if (error instanceof AccessError) {
          discard();
          setNotice(
            "This account cannot access your home server. Ask the person who manages it to check your access.",
          );
        } else {
          setNotice(
            "Sailfold couldn’t reach your home server. Check your connection and try again.",
          );
        }
        setStage("connection-error");
      } else if (operation === "unlock") {
        setStage("locked");
      } else {
        setStage("signed-out");
        setNotice(
          operation === "logout" || operation === "sign-out-device"
            ? "Sign-out needs attention. Open connection details for the next step."
            : error instanceof SignInCancelled
              ? "Sign-in was cancelled. You can try again when you’re ready."
              : "Sailfold couldn’t finish signing in. Try again, or ask the person who manages your home server for help.",
        );
      }
    } finally {
      running.current = false;
    }
  }
  runRef.current = run;

  const visible =
    active && !offline && !needsValidation.current && stage === "ready";
  const captureMember = protect.canAllowCapture ? workspace?.member : undefined;
  const rememberedCapture = useCaptureSettings(captureMember, () => applyCapture(false));
  const allowCapture = visible && rememberedCapture.allowed && privacy === "ready";

  useEffect(() => {
    if (allowCapture !== captureRequested.current) void applyCapture(allowCapture);
  }, [allowCapture, captureMember]);

  const unlock = useUnlockSettings(client, workspace?.member);

  const { palette, barStyle } = chrome(darkAppearance(appearance, useColorScheme()));
  const busy = stage === "browser" || stage === "connecting";

  if (privacy !== "ready")
    return (
      <View
        style={{
          backgroundColor: palette.canvas,
          flex: 1,
          justifyContent: "center",
          padding: 30,
        }}
      >
        {privacy === "checking" ? (
          <ActivityIndicator
            accessibilityLabel="Checking screen protection"
            color={palette.accent}
          />
        ) : (
          <Text
            accessibilityRole="alert"
            style={[type.input, { color: palette.ink }]}
          >
            Screen protection failed. Check the device log for Sailfold
            privacy diagnostics, then restart the app before signing in.
          </Text>
        )}
      </View>
    );

  return (
    <AppearanceContext.Provider value={appearance}>
    <SafeAreaProvider>
      <SafeAreaView style={{ flex: 1, backgroundColor: palette.canvas }}>
        <StatusBar barStyle={barStyle} />
        {workspace && (
          <Workspace
            key={workspace.member}
            {...workspace}
            initialNavigation={navigation.current}
            onNavigationChange={rememberNavigation}
            notification={notification}
            onNotificationOpened={clearNotification}
            ready={visible}
            logout={() => run("logout")}
            signOutDevice={(revoke) => {
              revocation.current = revoke;
              void run("sign-out-device");
            }}
            settings={{
              unlock,
              appearance,
              busy: appearanceBusy,
              error: appearanceError,
              chooseAppearance,
              capture: {
                ...rememberedCapture,
                allowed: capture.allowed,
                busy: capture.busy || rememberedCapture.busy,
                error: rememberedCapture.error || capture.error,
                available: protect.canAllowCapture,
              },
            }}
          />
        )}
        {active && (stage === "signing-out" || stage === "sign-out-unconfirmed") && (
          <SigningOut
            error={stage === "sign-out-unconfirmed" ? signOutError : undefined}
            retry={() => run("sign-out-device")}
            leave={() => run("logout")}
          />
        )}
        {active && !visible && stage !== "signing-out" && stage !== "sign-out-unconfirmed" && (
          <ScrollView
            contentContainerStyle={{
              flexGrow: 1,
              justifyContent: "center",
              padding: 24,
              gap: 14,
              width: "100%",
              maxWidth: 490,
              alignSelf: "center",
            }}
          >
            <Lockup height={56} />
            <RecordingInbox compact />
            {!client ? (
              <>
                <Label kind="heading">Connect to your household</Label>
                <Label>
                  This build isn’t connected to your household. Ask the person
                  who sent it for your household’s Sailfold install.
                </Label>
                <Action
                  title="Build details"
                  expanded={details}
                  onPress={() => setDetails(!details)}
                />
                {details && (
                  <Label>
                    Development build. Set the public connection details in
                    mobile/.env and rebuild.
                  </Label>
                )}
              </>
            ) : (
              <>
                <Label kind="heading">
                  {offline
                    ? "You’re offline"
                    : stage === "browser"
                      ? "Opening sign-in"
                      : stage === "connecting"
                        ? "Connecting to your home server"
                        : stage === "connection-error"
                          ? "Home server unavailable"
                          : stage === "expired"
                            ? "Sign in again"
                            : stage === "locked"
                              ? "Sailfold is locked"
                              : "Sign in to your household"}
                </Label>
                <Label kind={notice && !offline ? "alert" : "status"}>
                  {offline
                    ? "Reconnect to Wi-Fi or mobile data to continue."
                    : stage === "browser"
                      ? "Use your own household account in the browser. Sailfold will reopen when you finish."
                      : stage === "connecting"
                        ? workspace
                          ? "Reconnecting to your home server…"
                          : "Checking that your account can reach your home server…"
                        : stage === "expired"
                          ? "Your session expired or was rejected. Sign in again with your household account."
                          : stage === "locked"
                            ? "Unlock with your fingerprint, face or screen lock. Signing in again replaces the saved session."
                            : notice ||
                              "Use your own household account. Sign-in opens in the browser, then returns you here."}
                </Label>
                {busy && <ActivityIndicator color={palette.accent} />}
                {!busy &&
                  !offline &&
                  (authenticated.current ? (
                    <Action
                      title="Try connecting again"
                      primary
                      onPress={() => run("connect")}
                    />
                  ) : (
                    <>
                      {stage === "locked" && (
                        <Action
                          title="Unlock"
                          primary
                          onPress={() => run("unlock")}
                        />
                      )}
                      <Action
                        title={stage === "expired" || stage === "locked" ? "Sign in again" : "Sign in"}
                        primary={stage !== "locked"}
                        onPress={() => run("login")}
                      />
                    </>
                  ))}
                {!busy && authenticated.current && (
                  <Action title="Sign out" onPress={() => run("logout")} />
                )}
                {!busy && !offline && server && (
                  <ServerAddressForm address={server.address()} change={changeServer} />
                )}
                {!!diagnostic && (
                  <Action
                    title="Connection details"
                    expanded={details}
                    onPress={() => setDetails(!details)}
                  />
                )}
                {!!diagnostic && details && <Label>{diagnostic}</Label>}
              </>
            )}
          </ScrollView>
        )}
      </SafeAreaView>
    </SafeAreaProvider>
    </AppearanceContext.Provider>
  );
}
