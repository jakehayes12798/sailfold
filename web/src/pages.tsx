import { Empty, PageHeader } from './components.tsx';
import type { WebGateway } from './gateway.ts';
import type { Section } from './routes.ts';

export type Connection = { ready: boolean; gateway?: WebGateway; problem?: string };

/** "Good morning", "Good afternoon" or "Good evening" for the hour of the day. */
export function greeting(hour: number): string {
  if (hour < 12) return 'Good morning';
  return hour < 18 ? 'Good afternoon' : 'Good evening';
}

/** A menu entry, or an unknown address, that has no screen yet. */
export function NotBuilt({ section }: { section?: Section }) {
  return (
    <>
      <PageHeader title={section?.label ?? 'Page not found'} />
      <Empty title={section ? 'Not in the web app yet' : 'There is nothing at this address'}>
        {section ? 'This screen is still being built.' : 'Choose a place from the menu.'}
      </Empty>
    </>
  );
}
