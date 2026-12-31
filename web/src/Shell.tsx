import { Activity, Database, House, LayoutGrid, LogOut, MessageCircle, Users, type LucideIcon } from 'lucide-react';
import type { ReactNode, Ref } from 'react';
import { Button, ButtonLink, Icon, Lockup, Offline, PrivacyFooter, closeOnLeave, followLink } from './components.tsx';
import { sections, type SectionId } from './routes.ts';
import { ServicesMenu } from './ServicesMenu.tsx';
import { useFocusKeptClear } from './useFocusKeptClear.ts';
import type { Caller } from './useToolQuery.ts';

const icons: Record<SectionId, LucideIcon> = {
  home: House,
  lenses: LayoutGrid,
  ask: MessageCircle,
  activity: Activity,
  household: Users,
};

/** The signed-in frame: the menu (a top bar, or a bottom bar on a phone), the account menu and the page. */
export function Shell({
  name,
  access,
  current,
  menu = true,
  explorer,
  gateway,
  navigate,
  onSignOut,
  mainRef,
  children,
}: {
  name: string;
  access: 'read' | 'write';
  current?: SectionId;
  /** False on the admin address, which serves none of the household screens. */
  menu?: boolean;
  /** Where the data explorer is, for an administrator who is not on its address. */
  explorer?: string;
  /** Where the Services menu reads its list, once connected. */
  gateway?: Caller;
  navigate: (path: string) => void;
  onSignOut: () => void;
  mainRef?: Ref<HTMLElement>;
  children: ReactNode;
}) {
  useFocusKeptClear();
  return (
    <>
      <a className="skip" href="#main">
        Skip to content
      </a>
      <header className="topbar">
        <a className="brand" href="/dashboard" onClick={(event) => followLink(event, '/dashboard', navigate)}>
          <Lockup />
        </a>
        {menu && <nav className="nav" aria-label="Main">
          {sections.map((section) => (
            <a
              key={section.id}
              href={section.path}
              aria-current={section.id === current ? 'page' : undefined}
              onClick={(event) => followLink(event, section.path, navigate)}
            >
              <Icon of={icons[section.id]} />
              <span>{section.label}</span>
            </a>
          ))}
        </nav>}
        <div className="topbar-actions">
          {menu && <ServicesMenu gateway={gateway} navigate={navigate} />}
          <button type="button" className="account-button" popoverTarget="account" aria-label={`Account: ${name}`} onBlur={closeOnLeave('account')}>
            <span className="tile" aria-hidden="true" data-initial={name.trim().charAt(0).toUpperCase()} />
            <span className="account-name">{name}</span>
          </button>
        </div>
        <div id="account" className="account-menu" popover="auto" onBlur={closeOnLeave('account')}>
          <p>
            Signed in as <strong>{name}</strong>
          </p>
          <p className="muted small">{access === 'write' ? 'Read and write access' : 'Read-only access'}</p>
          {explorer && (
            <ButtonLink href={explorer}>
              <Icon of={Database} />
              Data explorer (home server or tailnet)
            </ButtonLink>
          )}
          <Button onClick={onSignOut}>
            <Icon of={LogOut} />
            Sign out
          </Button>
        </div>
      </header>
      <main id="main" className="page" tabIndex={-1} ref={mainRef}>
        <Offline />
        {children}
      </main>
      <PrivacyFooter />
    </>
  );
}
