import { dayName } from '@sailfold/shared/attention';
import { privacyNotice } from '@sailfold/shared/privacy';
import { Calendar, CircleAlert, CircleCheck, Clock, Info, Lock, TriangleAlert, type LucideIcon } from 'lucide-react';
import { useSyncExternalStore, type ComponentProps, type FocusEvent, type MouseEvent, type ReactNode } from 'react';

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

/**
 * Closes a popover once the keyboard leaves it and the button that opens it, so it never covers what has focus. Put it
 * on `onBlur` of both.
 */
export function closeOnLeave(id: string) {
  return (event: FocusEvent) => {
    const popover = document.getElementById(id);
    const next = event.relatedTarget as Element | null;
    // No next element is a click on something that takes no focus, which the browser's popover handles itself.
    if (!popover || !next || popover.contains(next) || next.getAttribute('popovertarget') === id) return;
    popover.hidePopover?.();
  };
}

export type ButtonKind = 'primary' | 'secondary' | 'tertiary' | 'destructive';

const buttonClass = (kind: ButtonKind) => (kind === 'secondary' ? 'button' : `button button-${kind}`);

/** A button. While `busy` it shows a spinner and takes no press; give it words that say what it is doing. */
export function Button({
  kind = 'secondary',
  busy = false,
  disabled,
  ...props
}: ComponentProps<'button'> & { kind?: ButtonKind; busy?: boolean }) {
  return <button type="button" className={buttonClass(kind)} disabled={busy || disabled} aria-busy={busy || undefined} {...props} />;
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

/** The plain page header: a sail holding the title and whose page it is. */
export function PageHeader({ title, context }: { title: string; context?: ReactNode }) {
  return <Band title={title} context={context} />;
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
 * The page header as a sail: whose page this is, its title and, under them, what needs the member. The curve is drawn
 * here so it follows the theme.
 */
export function Band({
  title,
  context,
  actions,
  children,
}: {
  title: string;
  context?: ReactNode;
  actions?: ReactNode;
  children?: ReactNode;
}) {
  return (
    <header className="band">
      <div className="band-head">
        <div>
          {context && <p className="muted">{context}</p>}
          <h1>{title}</h1>
        </div>
        {actions}
      </div>
      {children}
      <svg className="band-sail" viewBox="0 0 800 40" preserveAspectRatio="none" aria-hidden="true" focusable="false">
        <path d="M0 40V6Q200 44 400 24T800 2V40Z" />
      </svg>
    </header>
  );
}

/** The words for a reminder that is due: how late, or today. */
export const dueWords = (daysOverdue: number) =>
  daysOverdue > 0 ? `Overdue by ${daysOverdue} ${daysOverdue === 1 ? 'day' : 'days'}` : 'Due today';

/** Reminders as rows on a sail header. Each says in words how soon it is due. */
export function Needs({
  items,
}: {
  items: { key?: string; item: string; who: string; dueOn: string; daysOverdue: number; action?: ReactNode }[];
}) {
  if (!items.length) return null;
  return (
    <ul className="needs">
      {items.map((row, index) => {
        const ahead = row.daysOverdue < 0;
        return (
          <li key={row.key ?? index}>
            <Chip tone={ahead ? 'neutral' : 'attention'}>
              <Icon of={ahead ? Calendar : row.daysOverdue ? CircleAlert : Clock} />
              {ahead ? `Due ${dayName(row.dueOn)}` : dueWords(row.daysOverdue)}
            </Chip>
            <div className="row-text">
              <h3>{row.item}</h3>
              <p className="muted small">{[row.who, ahead ? '' : `due ${dayName(row.dueOn)}`].filter(Boolean).join(' · ')}</p>
            </div>
            {row.action}
          </li>
        );
      })}
    </ul>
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
