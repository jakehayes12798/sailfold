import { object, rows, type GatewayClient } from '@sailfold/shared/client';
import { Band } from '../components.tsx';
import { useAnswer } from '../results.tsx';
import { dated } from './dates.ts';

/**
 * How many accounts there are and how old the oldest balance is. No total is shown: what a card or loan reports is
 * owed, so adding the balances together would not be what the household has.
 */
function Summary({ gateway }: { gateway: GatewayClient }) {
  const query = useAnswer(gateway, 'list_finance_accounts', { person: 'me' });
  if (!query.items || query.error) return null;
  let accounts;
  try {
    accounts = rows(object(query.items[0]).accounts);
  } catch {
    return null; // The list of the same answer says what is wrong with it.
  }
  const times = accounts.map((row) => Date.parse(String(row.retrievedAt))).filter(Number.isFinite);
  return (
    <p>
      {accounts.length === 1 ? '1 account' : `${accounts.length} accounts`}.
      {times.length > 0 && ` Balances are not live; the oldest was retrieved ${dated(new Date(Math.min(...times)).toLocaleDateString('en-CA'))}.`}
    </p>
  );
}

export function FinanceHeader({ gateway, about }: { gateway: GatewayClient; about: string }) {
  return (
    <Band title="Finance" context={about}>
      {gateway.has('list_finance_accounts') && <Summary gateway={gateway} />}
    </Band>
  );
}
