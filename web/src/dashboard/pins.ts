import { GatewayError } from '@sailfold/shared/client';

/**
 * The pinned Home card, one per member and perspective, kept in this browser as the phone keeps it on the phone.
 * Only a tool name is stored under the member's opaque id: never a name or anything read from the Gateway.
 */
export type Perspective = 'personal' | 'household';

type Store = Pick<Storage, 'getItem' | 'setItem' | 'removeItem'>;

const key = (member: string, perspective: Perspective) => `sailfold.pin.${member}.${perspective}`;

const failed = (what: string, cause: unknown) =>
  new GatewayError(
    `This browser could not ${what} your pinned card (${cause instanceof Error ? cause.name : 'unknown cause'}). ` +
      'Allow site storage for Sailfold, then reload.',
  );

export function loadPin(member: string, perspective: Perspective, store: () => Store = () => localStorage): string {
  try {
    return store().getItem(key(member, perspective)) ?? '';
  } catch (cause) {
    throw failed('read', cause);
  }
}

/** Saves the pin; an empty tool removes it. */
export function storePin(member: string, perspective: Perspective, tool: string, store: () => Store = () => localStorage) {
  try {
    if (tool) store().setItem(key(member, perspective), tool);
    else store().removeItem(key(member, perspective));
  } catch (cause) {
    throw failed('save', cause);
  }
}
