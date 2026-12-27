import { featureLabel, type FeatureState } from '@sailfold/shared/attention';
import { privacyNotice } from '@sailfold/shared/privacy';
import { CircleAlert, CircleCheck, Info, Lock, TriangleAlert, type LucideIcon } from 'lucide-react';
import { useSyncExternalStore, type ComponentProps, type MouseEvent, type ReactNode } from 'react';

/** A Lucide line icon at the guide's size and stroke. Decorative: the words beside it carry the meaning. */
export function Icon({ of: Glyph }: { of: LucideIcon }) {
  return <Glyph className="icon" size={18} strokeWidth={1.7} aria-hidden="true" focusable="false" />;
}

/** Follows an in-app link without reloading the page. A modified click still opens a new tab or window. */
export function followLink(event: MouseEvent<HTMLAnchorElement>, path: string, navigate: (path: string) => void) {
  if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
  event.preventDefault();
  navigate(path);
}

export type ButtonKind = 'primary' | 'secondary' | 'tertiary' | 'destructive';

const buttonClass = (kind: ButtonKind) => (kind === 'secondary' ? 'button' : `button button-${kind}`);

export function Button({ kind = 'secondary', ...props }: ComponentProps<'button'> & { kind?: ButtonKind }) {
  return <button type="button" className={buttonClass(kind)} {...props} />;
}

/** A link that looks like a button, for actions that are a navigation. */
export function ButtonLink({ kind = 'secondary', ...props }: ComponentProps<'a'> & { kind?: ButtonKind }) {
  return <a className={buttonClass(kind)} {...props} />;
}

export type Tone = 'neutral' | 'info' | 'success' | 'attention' | 'danger';

const toneIcons: Record<Tone, LucideIcon> = {
  neutral: Info,
  info: Info,
  success: CircleCheck,
  attention: CircleAlert,
  danger: TriangleAlert,
};

export function Chip({ tone = 'neutral', children }: { tone?: Tone; children: ReactNode }) {
  return <span className={`chip tone-${tone}`}>{children}</span>;
}

/** A message about the page. A failure is announced at once; anything else politely. */
export function Note({ tone = 'info', children, action }: { tone?: Tone; children: ReactNode; action?: ReactNode }) {
  return (
    <div className={`note tone-${tone}`} role={tone === 'danger' ? 'alert' : 'status'}>
      <Icon of={toneIcons[tone]} />
      <p>{children}</p>
      {action}
    </div>
  );
}

export function PageHeader({ title, context }: { title: string; context?: ReactNode }) {
  return (
    <header>
      {context && <p className="muted">{context}</p>}
      <h1>{title}</h1>
    </header>
  );
}

export function Loading({ what }: { what: string }) {
  return (
    <div role="status" aria-busy="true">
      <p className="muted">Loading {what}…</p>
      <div aria-hidden="true">
        <div className="skeleton" />
        <div className="skeleton" />
        <div className="skeleton" />
      </div>
    </div>
  );
}

/** Nothing to show yet. Say what the place is for and how to fill it; never imply data exists. */
export function Empty({ title, children, action }: { title: string; children: ReactNode; action?: ReactNode }) {
  return (
    <section className="blank">
      <h2>{title}</h2>
      <p className="muted">{children}</p>
      {action && <div className="actions">{action}</div>}
    </section>
  );
}

/** Something did not load. The message names the cause and the next step. */
export function Failed({ message, onRetry, retry = 'Try again' }: { message: string; onRetry: () => void; retry?: string }) {
  return (
    <Note tone="danger" action={<Button onClick={onRetry}>{retry}</Button>}>
      {message}
    </Note>
  );
}

export function NoAccess({ action }: { action?: ReactNode }) {
  return (
    <section className="blank">
      <Icon of={Lock} />
      <h2>You do not have access to this</h2>
      <p className="muted">
        Your account cannot read this. Nothing was shown or changed. The person who owns it can share it with you.
      </p>
      {action && <div className="actions">{action}</div>}
    </section>
  );
}

export function Row({
  lead,
  title,
  detail,
  level = 3,
  children,
}: {
  lead: ReactNode;
  title: string;
  detail: string;
  /** 2 where the row sits directly under the page title, so no heading level is skipped. */
  level?: 2 | 3;
  children?: ReactNode;
}) {
  const Heading = `h${level}` as const;
  return (
    <div className="row">
      <span className="tile">{lead}</span>
      <div className="row-text">
        <Heading>{title}</Heading>
        <p className="muted small">{detail}</p>
      </div>
      {children}
    </div>
  );
}

/** The Sailfold mark at header and menu size. Decorative: the name is written beside it. */
export function Mark() {
  return <span className="mark" aria-hidden="true" />;
}

/** The Sailfold mark and drawn wordmark, which the style guide says not to reset in a font. */
export function Lockup() {
  return <span className="lockup" role="img" aria-label="Sailfold" />;
}

/**
 * The single most urgent item on Home. The title says what and when, the detail where it came from and who can see it.
 * When nothing is urgent, use the clear state and say what comes next. Never show more than one on a page.
 */
export function FeatureCard({
  title,
  detail,
  actions = [],
  ...item
}: FeatureState & { title: string; detail: string; actions?: [ReactNode?, ReactNode?] }) {
  return (
    <section className="feature">
      <Chip tone={item.state === 'clear' ? 'success' : 'attention'}>
        <Icon of={item.state === 'clear' ? CircleCheck : CircleAlert} />
        {featureLabel(item)}
      </Chip>
      <h2>{title}</h2>
      <p className="muted">{detail}</p>
      {actions.length > 0 && <div className="actions">{actions}</div>}
    </section>
  );
}

/** Said while the browser has no network, so old rows are not taken for current ones. */
export function Offline() {
  const online = useSyncExternalStore(
    onNetworkChange,
    () => navigator.onLine !== false,
    () => true,
  );
  if (online) return null;
  return (
    <Note tone="attention">
      You are offline. What is on screen may be out of date and changes cannot be saved. Check this device’s connection, then use
      Try again or reload the page.
    </Note>
  );
}

function onNetworkChange(changed: () => void) {
  addEventListener('online', changed);
  addEventListener('offline', changed);
  return () => {
    removeEventListener('online', changed);
    removeEventListener('offline', changed);
  };
}

/** Who can read what is stored. It is on every page, signed in or not. */
export function PrivacyFooter() {
  return (
    <footer className="privacy muted small">
      <p>{privacyNotice}</p>
    </footer>
  );
}

/** Confirms something that just happened, with Undo where it can be undone. */
export function Toast({ children, onUndo }: { children: ReactNode; onUndo?: () => void }) {
  return (
    <div className="toast" role="status">
      <span>{children}</span>
      {onUndo && <Button onClick={onUndo}>Undo</Button>}
    </div>
  );
}
