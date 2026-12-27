import { operatorAccess } from '@sailfold/shared/privacy';
import { House, MessageCircle, UserRound } from 'lucide-react';
import type { ReactNode } from 'react';
import { ButtonLink, Icon, Lockup, PrivacyFooter, Row } from './components.tsx';

/**
 * What a visitor sees before signing in. This page is public: it holds no household data, and claims only what the
 * product does today. The owner approves changes to its wording.
 */
export function Welcome({ signIn, children }: { signIn?: string; children?: ReactNode }) {
  return (
    <>
      <main className="welcome">
        <Lockup />
        <h1>Your household, in clear view.</h1>
        <p className="lead">
          Sailfold is a private record keeper for one household. It brings things like pet care, health records, bills
          and money together on a computer the household runs itself.
        </p>
        <div className="welcome-action">
          {children}
          {signIn && (
            <>
              <ButtonLink kind="primary" href={signIn}>
                Sign in with Google
              </ButtonLink>
              <p className="muted small">For members of this household only.</p>
          </>
        )}
      </div>
      <ul className="points">
        <li>
          <Row
            level={2}
            lead={<Icon of={UserRound} />}
            title="Your own sign-in"
            detail={`Each person signs in as themselves. Living in the same household does not by itself share your records with another member. ${operatorAccess}`}
          />
        </li>
        <li>
          <Row
            level={2}
            lead={<Icon of={MessageCircle} />}
            title="Plain about AI"
            detail="If you ask an AI assistant about your records, the details it reads are sent to that AI service."
          />
        </li>
        <li>
          <Row
            level={2}
            lead={<Icon of={House} />}
            title="This website is new"
            detail="You can sign in here today. Most screens are still being built."
          />
        </li>
      </ul>
    </main>
    <PrivacyFooter />
    </>
  );
}
