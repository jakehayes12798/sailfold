import type { ReactNode } from 'react';
import { ButtonLink, Empty, NoAccess, PageHeader } from '../components.tsx';

/** The admin address: the explorer for a named administrator, and nothing for anyone else. */
export function ExplorerSite({ children }: { children: ReactNode }) {
  return children ? (
    <>
      <PageHeader title="Data explorer" context="Read only. Every view is written to the access log." />
      {children}
    </>
  ) : (
    <NoAccess />
  );
}

/** The public site, where the explorer is not served: point an administrator to its address. */
export function ExplorerElsewhere({ url }: { url: string }) {
  return (
    <>
      <PageHeader title="Data explorer" />
      <Empty title="Not served on this address" action={<ButtonLink href={url}>Open the data explorer</ButtonLink>}>
        It answers only from the home server or a tailnet device.
      </Empty>
    </>
  );
}
