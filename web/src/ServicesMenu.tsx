import { connectedServices, serviceLink, type ConnectedService } from '@sailfold/shared/services';
import { Grip } from 'lucide-react';
import { useEffect, useState } from 'react';
import { Failed, Icon, Mark, closeOnLeave, followLink } from './components.tsx';
import { servicesPath } from './routes.ts';
import { checkServices } from './services/health.ts';
import { iconFor } from './services/icons.ts';
import { useToolQuery, type Caller } from './useToolQuery.ts';

/** The header button that opens the household's other services. The browser's popover handles Escape and focus order. */
export function ServicesMenu({ gateway, navigate }: { gateway?: Caller; navigate: (path: string) => void }) {
  // The list is read when the menu opens, so it shows what was just saved here or by another member.
  const [opened, setOpened] = useState(0);
  const [open, setOpen] = useState(false);
  return (
    <>
      <button type="button" className="services-button" popoverTarget="services" aria-label="Services" onBlur={closeOnLeave('services')}>
        <Icon of={Grip} />
        <span>Services</span>
      </button>
      <nav
        id="services"
        className="account-menu services-menu"
        popover="auto"
        aria-label="Services"
        onBlur={closeOnLeave('services')}
        onToggle={(event: { newState: string }) => {
          setOpen(event.newState === 'open');
          if (event.newState === 'open') setOpened((count) => count + 1);
        }}
      >
        <ul>
          <li>
            <span className="service" aria-current="true">
              <Mark />
              <span>
                <strong>Sailfold</strong>
                <span className="muted small">You are here</span>
              </span>
            </span>
          </li>
          {gateway && opened > 0 && <Services gateway={gateway} opened={opened} open={open} />}
        </ul>
        {opened > 0 && !gateway && <p className="muted small">Still connecting to your home server.</p>}
        <a
          className="service"
          href={servicesPath}
          onClick={(event) => {
            event.currentTarget.closest<HTMLElement>('[popover]')?.hidePopover?.();
            followLink(event, servicesPath, navigate);
          }}
        >
          Manage services
        </a>
      </nav>
    </>
  );
}

function Services({ gateway, opened, open }: { gateway: Caller; opened: number; open: boolean }) {
  const list = useToolQuery<ConnectedService>(gateway, 'list_connected_services', undefined, connectedServices, opened);
  const down = useDown(list.items, opened, open);
  if (list.error)
    return (
      <li>
        <Failed message={list.error} onRetry={list.retry} />
      </li>
    );
  if (!list.items) return <li className="muted small">Loading services…</li>;
  return (
    <>
      {list.items
        .filter((service) => service.enabled)
        .map((service) => (
          <li key={service.id}>
            <Service service={service} down={down[service.url]} />
          </li>
        ))}
    </>
  );
}

/** Which addresses are not answering. They are checked only while the menu is open. */
function useDown(services: ConnectedService[] | undefined, opened: number, open: boolean) {
  const [down, setDown] = useState<Record<string, boolean>>({});
  const addresses = JSON.stringify((services ?? []).filter((service) => service.enabled).map((service) => service.url));
  useEffect(() => {
    if (!open || addresses === '[]') return;
    let current = true;
    setDown({});
    void checkServices(
      JSON.parse(addresses) as string[],
      window.location,
      (url, options) => fetch(url, options),
      (address, isDown) => current && setDown((marks) => ({ ...marks, [address]: isDown })),
    );
    return () => {
      current = false;
    };
  }, [addresses, opened, open]);
  return down;
}

function Service({ service, down }: { service: ConnectedService; down?: boolean }) {
  const href = serviceLink(service.url);
  const Glyph = iconFor[service.icon];
  const body = (
    <>
      <Glyph className="service-icon" size={24} strokeWidth={1.7} aria-hidden="true" focusable="false" />
      <span>
        <strong>{service.name}</strong>
        {service.subtitle && <span className="muted small">{service.subtitle}</span>}
        {!href && <span className="muted small">No address yet</span>}
        {down && <span className="service-down small">Not responding</span>}
      </span>
    </>
  );
  return href ? (
    <a className="service" href={href} rel="noreferrer">
      {body}
    </a>
  ) : (
    <span className="service">{body}</span>
  );
}
