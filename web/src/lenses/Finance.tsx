import type { GatewayClient } from '@sailfold/shared/client';
import { accountsSummary } from '@sailfold/shared/memberViews';
import { Band } from '../components.tsx';
import { useToolQuery } from '../useToolQuery.ts';

/** The header's facts about the accounts. */
function Summary({ gateway, refresh }: { gateway: GatewayClient; refresh: number }) {
  const query = useToolQuery<unknown>(gateway, 'list_finance_accounts', { person: 'me' }, (data) => [data], refresh);
  if (!query.items || query.error) return null;
  try {
    return <p>{accountsSummary(query.items[0])}</p>;
  } catch {
    return null; // The list of the same answer says what is wrong with it.
  }
}

/** `refresh` changes when the accounts list is asked again, so the header is asked again with it. */
export function FinanceHeader({ gateway, about, refresh }: { gateway: GatewayClient; about: string; refresh: number }) {
  return (
    <Band title="Finance" context={about}>
      {gateway.has('list_finance_accounts') && <Summary gateway={gateway} refresh={refresh} />}
    </Band>
  );
}
