import type { WebGateway } from './gateway.ts';
import type { ReactNode } from 'react';
import { Failed, Loading } from './components.tsx';
import type { Connection } from './pages.tsx';

/** A screen that needs the Gateway: it shows the connection's state until there is one. */
export function Connected({
  connection,
  onReconnect,
  children,
}: {
  connection: Connection;
  onReconnect: () => void;
  children: (gateway: WebGateway) => ReactNode;
}) {
  if (connection.problem) return <Failed message={connection.problem} onRetry={onReconnect} retry="Reconnect" />;
  return connection.gateway ? children(connection.gateway) : <Loading what="your household data" />;
}
