import { connectedServices, serviceLink, type ConnectedService } from '@sailfold/shared/services';
import { Grip } from 'lucide-react';
import { useState } from 'react';
import { Failed, Icon, Mark, followLink } from './components.tsx';
import { servicesPath } from './routes.ts';
import { iconFor } from './services/icons.ts';
import { useToolQuery, type Caller } from './useToolQuery.ts';

/** The header button that opens the household's other services. The browser's popover handles Escape and focus order. */
export function ServicesMenu({ gateway, navigate }: { gateway?: Caller; navigate: (path: string) => void }) {
  // The list is read when the menu opens, so it shows what was just saved here or by another member.
  const [opened, setOpened] = useState(0);
  return (
    <>
      <button type="button" className="services-button" popoverTarget="services" aria-label="Services">
        <Icon of={Grip} />
        <span>Services</span>
      </button>
      <nav
        id="services"
        className="account-menu services-menu"
        popover="auto"
        aria-label="Services"
        onToggle={(event: { newState: string }) => event.newState === 'open' && setOpened((count) => count + 1)}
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
          {gateway && opened > 0 && <Services gateway={gateway} opened={opened} />}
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

function Services({ gateway, opened }: { gateway: Caller; opened: number }) {
  const list = useToolQuery<ConnectedService>(gateway, 'list_connected_services', undefined, connectedServices, opened);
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
            <Service service={service} />
          </li>
        ))}
    </>
  );
}

function Service({ service }: { service: ConnectedService }) {
  const href = serviceLink(service.url);
  const Glyph = iconFor[service.icon];
  const body = (
    <>
      <Glyph className="service-icon" size={24} strokeWidth={1.7} aria-hidden="true" focusable="false" />
      <span>
        <strong>{service.name}</strong>
        {service.subtitle && <span className="muted small">{service.subtitle}</span>}
        {!href && <span className="muted small">No address yet</span>}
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
