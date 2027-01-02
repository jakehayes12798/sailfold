import { message } from '@sailfold/shared/client';
import { ActivityCenter } from './activity.tsx';
import { Ask } from './ask.tsx';
import { useCallback, useEffect, useRef, useState } from 'react';
import { AdminApp } from './admin/AdminApp.tsx';
import { ExplorerElsewhere, ExplorerSite } from './admin/ExplorerPages.tsx';
import { Failed, Loading, Note, followLink } from './components.tsx';
import { locationRead } from '@sailfold/shared/location';
import { webGateway } from './gateway.ts';
import { Home } from './dashboard/Home.tsx';
import { Lenses } from './lenses/LensPages.tsx';
import { Connected } from './connected.tsx';
import { NotBuilt, type Connection } from './pages.tsx';
import { People } from './photos/People.tsx';
import { HouseholdLocationPage } from './HouseholdLocation.tsx';
import { forgetPush, syncPush } from './push.ts';
import { householdLocationPath, recordingsPath, sectionAt, servicesPath } from './routes.ts';
import { Recordings } from './recordings/Recordings.tsx';
import { ServiceSettings } from './services/ServiceSettings.tsx';
import { loadSession, signInProblem, signInUrl, signOut, type Session } from './session.ts';
import { Shell } from './Shell.tsx';
import { Welcome } from './Welcome.tsx';

export function App() {
  const [session, setSession] = useState<Session>();
  const [error, setError] = useState<string>();
  const [problem] = useState(() => signInProblem(location.search));
  const [path, setPath] = useState(() => location.pathname);
  const [ended, setEnded] = useState(false);
  const wasSignedIn = useRef(false);
  const main = useRef<HTMLElement>(null);

  const refresh = useCallback(async () => {
    try {
      const next = await loadSession();
      setSession(next);
      setError(undefined);
      setEnded(wasSignedIn.current && !next.signedIn);
      if (next.signedIn) wasSignedIn.current = true;
      // /dashboard is the signed-in address; / is where signed-out visitors land.
      if (next.signedIn && location.pathname === '/') {
        history.replaceState(null, '', '/dashboard');
        setPath('/dashboard');
      }
    } catch (cause) {
      setSession(undefined);
      setError(cause instanceof Error ? cause.message : String(cause));
    }
  }, []);

  useEffect(() => {
    void refresh();
    // A session can expire or be signed out elsewhere, and the back button can restore an old page.
    const recheck = () => {
      if (document.visibilityState === 'visible') void refresh();
    };
    // Back and Forward start the keyboard and a screen reader at the page, as the menu does.
    const moved = () => {
      setPath(location.pathname);
      main.current?.focus({ preventScroll: true });
    };
    addEventListener('pageshow', recheck);
    addEventListener('online', recheck);
    addEventListener('popstate', moved);
    document.addEventListener('visibilitychange', recheck);
    return () => {
      removeEventListener('pageshow', recheck);
      removeEventListener('online', recheck);
      removeEventListener('popstate', moved);
      document.removeEventListener('visibilitychange', recheck);
    };
  }, [refresh]);

  // One connection per session token. `attempt` reconnects after a failure even when the token is unchanged.
  // The admin address serves only the explorer, not /mcp, so there is nothing to connect to there.
  const adminSite = session?.signedIn === true && session.adminSite === true;
  const csrfToken = session?.signedIn && !adminSite ? session.csrfToken : undefined;
  const [attempt, setAttempt] = useState(0);
  const [connection, setConnection] = useState<Connection>({ ready: false });

  useEffect(() => {
    if (!csrfToken) return;
    let live = true;
    setConnection({ ready: false });
    const gateway = webGateway(csrfToken, () => void refresh());
    gateway.connect().then(
      () => live && setConnection({ ready: true, gateway }),
      (cause) => live && setConnection({ ready: false, problem: message(cause) }),
    );
    return () => {
      live = false;
      gateway.close();
    };
  }, [csrfToken, attempt, refresh]);

  // Each sign-in keeps this browser's notifications alive, or drops another member's subscription from it.
  useEffect(() => {
    if (csrfToken) void syncPush({ csrfToken }).catch((cause) => console.warn('Notifications could not be checked.', cause));
  }, [csrfToken]);

  // A clicked notification reuses an open window.
  useEffect(() => {
    const worker = navigator.serviceWorker;
    if (!worker) return;
    const open = ({ data }: MessageEvent) => {
      if (data?.type !== 'sailfold:open' || !String(data.path).startsWith('/dashboard/activity')) return;
      history.pushState(null, '', data.path);
      setPath(location.pathname);
    };
    worker.addEventListener('message', open);
    worker.startMessages();
    return () => worker.removeEventListener('message', open);
  }, []);

  const section = sectionAt(path);
  const atExplorer = path.startsWith('/dashboard/admin');
  const atRecordings = path.replace(/\/+$/, '') === recordingsPath;
  const atServices = path.replace(/\/+$/, '') === servicesPath;
  const atLocation = path.replace(/\/+$/, '') === householdLocationPath;
  const title = session?.signedIn
    ? adminSite || atExplorer
      ? 'Data explorer'
      : atRecordings
        ? 'Recordings'
        : atServices
          ? 'Services'
          : atLocation ? 'Household Location' : (section?.label ?? 'Page not found')
    : undefined;

  useEffect(() => {
    document.title = title ? `${title} · Sailfold` : 'Sailfold';
  }, [title]);

  function navigate(to: string) {
    history.pushState(null, '', to);
    setPath(to);
    scrollTo(0, 0);
    // A screen reader and the keyboard start at the new page, not where the menu was.
    main.current?.focus({ preventScroll: true });
  }

  async function reconnect() {
    // A refused request can mean the CSRF token is stale, so read the session again first.
    await refresh();
    setAttempt((count) => count + 1);
  }

  async function leave(token: string) {
    try {
      await forgetPush();
      const address = await signOut(token);
      wasSignedIn.current = false;
      setSession(undefined);
      location.assign(address);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : String(cause));
    }
  }

  const signInAt = session && !session.signedIn ? session.signInAt : undefined;

  if (session?.signedIn)
    return (
      <Shell
        name={session.name}
        access={session.access}
        current={section?.id}
        menu={!adminSite}
        gateway={connection.gateway}
        explorer={session.admin && !session.admin.here ? session.admin.url : undefined}
        navigate={navigate}
        onSignOut={() => void leave(session.csrfToken)}
        mainRef={main}
      >
        {error && <Failed message={error} onRetry={() => void refresh()} />}
        {adminSite ? (
          <ExplorerSite>{session.admin?.here && <AdminApp csrfToken={session.csrfToken} />}</ExplorerSite>
        ) : atExplorer && session.admin ? (
          <ExplorerElsewhere url={session.admin.url} />
        ) : atRecordings ? (
          <Connected connection={connection} onReconnect={() => void reconnect()}>
            {(gateway) => <Recordings gateway={gateway} />}
          </Connected>
        ) : atServices ? (
          <Connected connection={connection} onReconnect={() => void reconnect()}>
            {(gateway) => <ServiceSettings gateway={gateway} canWrite={session.access === 'write'} />}
          </Connected>
        ) : section?.id === 'home' ? (
          <Home
            name={session.name}
            member={session.member}
            connection={connection}
            onReconnect={() => void reconnect()}
            navigate={navigate}
            now={new Date()}
          />
        ) : section?.id === 'lenses' ? (
          <Lenses path={path} connection={connection} onReconnect={() => void reconnect()} navigate={navigate} />
        ) : section?.id === 'ask' || section?.id === 'activity' ? (
          <Connected connection={connection} onReconnect={() => void reconnect()}>
            {(gateway) =>
              section.id === 'ask' ? (
                <Ask gateway={gateway} path={path} navigate={navigate} />
              ) : (
                <ActivityCenter gateway={gateway} navigate={navigate} csrfToken={session.csrfToken} path={path} />
              )
            }
          </Connected>
        ) : atLocation ? (
          <Connected connection={connection} onReconnect={() => void reconnect()}>
            {(gateway) => <HouseholdLocationPage gateway={gateway} />}
          </Connected>
        ) : section?.id === 'household' ? (
          <Connected connection={connection} onReconnect={() => void reconnect()}>
            {(gateway) => <>
              {gateway.has(locationRead) && <a href={householdLocationPath}
                onClick={(event) => followLink(event, householdLocationPath, navigate)}>Household Location</a>}
              <People gateway={gateway} />
            </>}
          </Connected>
        ) : (
          <NotBuilt section={section} />
        )}
      </Shell>
    );

  return (
    <Welcome signIn={session?.configured && !signInAt ? signInUrl(path + location.search) : undefined}>
      {problem && <Note tone="danger">{problem}</Note>}
      {ended && <Note tone="attention">Your session ended. Sign in again to carry on.</Note>}
      {error && <Failed message={error} onRetry={() => void refresh()} />}
      {!session && !error && <Loading what="your sign-in" />}
      {signInAt && (
        <Note>
          Sign in on <a href={signInAt}>the Sailfold website</a>, then reload this page.
        </Note>
      )}
      {session && !session.configured && (
        <Note>Web sign-in is not set up on your home server yet. The household administrator can follow the web app guide.</Note>
      )}
    </Welcome>
  );
}
