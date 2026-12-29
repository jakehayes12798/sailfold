import type { GatewayClient } from '@sailfold/shared/client';
import { useRef, type MouseEvent } from 'react';
import { closeOnLeave, followLink } from './components.tsx';
import { switcherSplit } from './lenses/petsModel.ts';
import { contentPath, photos } from './photos/model.ts';
import { useAnswer } from './results.tsx';

/** A pet or a person that a Lens shows one at a time. */
export type Subject = { id: string; name: string };

/** The profile photo of a subject at the size of a face, or its initial. Decorative: the name is written beside it. */
export function Face({ gateway, subject }: { gateway: GatewayClient; subject: Subject }) {
  return gateway.has('list_attachments') ? (
    <Photo gateway={gateway} subject={subject} />
  ) : (
    <span className="face" aria-hidden="true">{subject.name.charAt(0).toUpperCase()}</span>
  );
}

function Photo({ gateway, subject }: { gateway: GatewayClient; subject: Subject }) {
  const list = useAnswer(gateway, 'list_attachments', { subjectId: subject.id });
  let id: string | undefined;
  try {
    if (list.items) id = photos(list.items[0]).find((photo) => photo.kind === 'profile')?.id;
  } catch {
    id = undefined; // The subject's own page says what is wrong with its photo.
  }
  return (
    <span className="face" aria-hidden="true">
      {id ? <img src={contentPath(id)} alt="" /> : subject.name.charAt(0).toUpperCase()}
    </span>
  );
}

/**
 * A row of faces to move between subjects. Past seven, the first six show with "+N more". With `href` each is a link,
 * otherwise a button, for a choice that must not go into the address.
 */
export function Switcher<T extends Subject>({
  label,
  list,
  current,
  needs = () => false,
  gateway,
  href,
  onPick,
}: {
  label: string;
  list: T[];
  current: string;
  needs?: (subject: T) => boolean;
  gateway: GatewayClient;
  href?: (subject: T) => string;
  onPick: (subject: T) => void;
}) {
  const popover = useRef<HTMLDivElement>(null);
  const { shown, hidden } = switcherSplit(list, current);
  const face = (subject: T) => {
    const content = (
      <>
        <Face gateway={gateway} subject={subject} />
        <span>{subject.name}</span>
        {needs(subject) && (
          <>
            <span className="flag" aria-hidden="true">!</span>
            <span className="visually-hidden">, needs you</span>
          </>
        )}
      </>
    );
    const picked = () => popover.current?.hidePopover?.();
    return href ? (
      <a
        key={subject.id}
        href={href(subject)}
        aria-current={subject.id === current ? 'page' : undefined}
        onClick={(event: MouseEvent<HTMLAnchorElement>) => {
          picked();
          followLink(event, href(subject), () => onPick(subject));
        }}
      >
        {content}
      </a>
    ) : (
      <button
        key={subject.id}
        type="button"
        aria-pressed={subject.id === current}
        onClick={() => {
          picked();
          onPick(subject);
        }}
      >
        {content}
      </button>
    );
  };
  return (
    <nav className="switcher" aria-label={label}>
      {shown.map(face)}
      {hidden.length > 0 && (
        <>
          <button type="button" className="button" popoverTarget="more-subjects" onBlur={closeOnLeave('more-subjects')}>
            +{hidden.length} more
            {hidden.some(needs) && (
              <>
                <span className="flag" aria-hidden="true">!</span>
                <span className="visually-hidden">, one needs you</span>
              </>
            )}
          </button>
          <div id="more-subjects" className="more-subjects" popover="auto" ref={popover} onBlur={closeOnLeave('more-subjects')}>
            {hidden.map(face)}
          </div>
        </>
      )}
    </nav>
  );
}
