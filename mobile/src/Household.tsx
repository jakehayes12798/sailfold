import { Authority } from "./Authority";
import { Capabilities } from "./Capabilities";
import { Devices } from "./Devices";
import { HealthSummaries } from "./HealthSummaries";
import { AppUsage } from "./AppUsage";
import { Integrations } from "./Integrations";
import { PeoplePhotos } from "./PeoplePhotos";
import { Services } from "./Services";
import React, { useRef, useState } from "react";
import { RecordingInbox } from "./RecordingInbox";
import { recordingShares } from "./recordingShares";
import { AccessError, message } from "./gateway";
import { canRevokeShares, grants, revoke, shareActive } from "@sailfold/shared/grants";
import { SharingOverview } from "./SharingOverview";
import { HouseholdLocationScreen } from "./HouseholdLocation";
import { locationRead } from "@sailfold/shared/location";
import { Action, Card, DecisionModal, Label } from "./ui";
import { Results } from "./Results";
import { useScreenSession } from "./workspaceState";
import type { Screen } from "./Workspace";

const sections = [
  { title: "Household Location", detail: "See the household map and manage your location sharing." },
  { title: "Services", detail: "Open and manage your household’s other apps." },
  { title: "Connections", detail: "Check linked banks, patient portals and app events." },
  {
    title: "Profile photos",
    detail: "Set the photo that shows who is who.",
  },
  {
    title: "Sharing",
    detail: "Review who can see your records and remove an existing share.",
  },
  {
    title: "Automation",
    detail: "Review reminder checks and pause them when needed.",
  },
  {
    title: "Devices",
    detail: "Manage signed-in devices and check this phone’s permissions.",
  },
];

export function Household(screen: Screen) {
  const { gateway, detail, open, scrollToTop, signOut } = screen;
  // Releasing the phone forgets its app usage registration, so that card reads it again.
  const [releases, setReleases] = useState(0);
  if (detail === "Household Location") return <HouseholdLocationScreen gateway={gateway} />;
  if (detail === "Services")
    return <Services gateway={gateway} scrollToTop={scrollToTop} />;
  if (detail === "Connections")
    return <Integrations gateway={gateway} scrollToTop={scrollToTop} />;
  if (detail === "Automation")
    return gateway.has("get_mobile_authority") ? (
      <Authority gateway={gateway} />
    ) : (
      <Label>
        Reminder checks aren’t available with your current access. Ask your home
        server operator for help.
      </Label>
    );
  if (detail === "Devices")
    return (
      <>
        {gateway.has("list_mobile_devices") ? (
          <Devices gateway={gateway} scrollToTop={scrollToTop} signOut={signOut} />
        ) : (
          <Label>
            Device sessions aren’t available for this sign-in. Sign in again.
            If the list is still missing, ask your home server operator to verify native session registration.
          </Label>
        )}
        <Capabilities />
        {!!screen.member && (
          <HealthSummaries gateway={gateway} member={screen.member} onReleased={() => setReleases((value) => value + 1)} />
        )}
        {!!screen.member && <AppUsage key={releases} gateway={gateway} member={screen.member} />}
      </>
    );
  if (detail === "Sharing") return <Sharing {...screen} />;
  if (detail === "Profile photos") return <PeoplePhotos gateway={gateway} />;
  if (detail === "Call recordings") return <RecordingInbox gateway={gateway} />;
  return (
    <>
      {recordingShares && (
        <Card>
          <Action
            title="Call recordings"
            onPress={() => open("Household", "Call recordings")}
          />
          <Label>Review audio shared from Phone.</Label>
        </Card>
      )}
      {sections.filter((section) => section.title !== "Household Location" || gateway.has(locationRead)).map((section) => (
        <Card key={section.title}>
          <Action
            title={section.title}
            primary={section.title === "Connections"}
            onPress={() => open("Household", section.title)}
          />
          <Label>{section.detail}</Label>
        </Card>
      ))}
    </>
  );
}

type Grant = ReturnType<typeof grants>[number];
type Phase = "confirm" | "revoking" | "checking" | "retry" | "unknown";

function Sharing({ gateway, open, scrollToTop }: Screen) {
  const { revision } = useScreenSession();
  const [selected, setSelected] = useState<{
    grant: Grant;
    revision: number;
  }>();
  const [refresh, setRefresh] = useState(0);
  const [notice, setNotice] = useState("");
  const [error, setError] = useState("");
  const [phase, setPhase] = useState<Phase>("confirm");
  const pending = useRef(false);
  const canRevoke = canRevokeShares(gateway);

  function finish(text: string) {
    setNotice(text);
    setSelected(undefined);
    setRefresh((value) => value + 1);
  }

  async function submit(checkOnly: boolean) {
    if (!selected || pending.current || (!checkOnly && !canRevoke)) return;
    pending.current = true;
    setError("");
    setPhase(checkOnly ? "checking" : "revoking");
    try {
      if (checkOnly) {
        const active = await shareActive(gateway, selected.grant.id);
        if (active) {
          setSelected((previous) => previous && { ...previous, revision });
          setError(
            "This share is still listed as active. You can review it and try revoking again.",
          );
          setPhase("retry");
        } else {
          finish(
            "This share is no longer listed as active. Other shares or guardianship may still allow access.",
          );
        }
      } else {
        await revoke(gateway, selected.grant.id);
        finish(
          "This share was revoked. Other shares or guardianship may still allow access.",
        );
      }
    } catch (reason) {
      setError(message(reason));
      setPhase(
        !checkOnly && reason instanceof AccessError ? "retry" : "unknown",
      );
    } finally {
      pending.current = false;
    }
  }

  const busy = phase === "revoking" || phase === "checking";
  function close() {
    setSelected(undefined);
    if (needsCheck) setRefresh((value) => value + 1);
  }
  const needsCheck =
    phase === "unknown" || phase === "checking" || (!!selected && selected.revision !== revision);
  return (
    <>
      {selected && (
        <DecisionModal title="Revoke Health access?" busy={busy} dismiss={close}>
          {!needsCheck && (
            <>
              <Label>{selected.grant.title}</Label>
              <Label>{selected.grant.detail}</Label>
            </>
          )}
          <Label>
            This removes the selected share immediately. Other shares or
            guardianship may still allow access.
          </Label>
          {busy && (
            <Label kind="status">
              {phase === "revoking"
                ? "Revoking this share…"
                : "Checking whether this share is still active…"}
            </Label>
          )}
          {!!error && <Label kind="alert">{error}</Label>}
          {needsCheck ? (
            <Action
              title="Check whether access was removed"
              primary
              disabled={busy || !gateway.has("list_health_shares")}
              busy={phase === "checking" && "Checking…"}
              onPress={() => submit(true)}
            />
          ) : (
            <Action
              title={
                phase === "retry" ? "Retry revocation" : "Revoke this share"
              }
              destructive
              disabled={busy || !canRevoke}
              busy={phase === "revoking" && "Revoking…"}
              onPress={() => submit(false)}
            />
          )}
          <Action
            title={needsCheck ? "Return to sharing" : "Cancel"}
            disabled={busy}
            onPress={close}
          />
        </DecisionModal>
      )}
      {!!notice && <Label kind="status">{notice}</Label>}
      <Label>
        Each person chooses what to share. Use your home server to create a new
        share.
      </Label>
      <Results
        gateway={gateway}
        tool="list_health_shares"
        title="Active Health shares"
        refreshToken={refresh}
        retainOnRefresh={false}
        emptyMessage="No active Health shares are visible to your account."
        project={(data) =>
          grants(data).map((grant) => ({
            ...grant,
            action: canRevoke && !selected && !!grant.id && (
              <Action
                title={"Revoke share · " + grant.title}
                destructive
                onPress={() => {
                  setSelected({ grant, revision });
                  setPhase("confirm");
                  setNotice("");
                  setError("");
                  scrollToTop?.();
                }}
              />
            ),
          }))
        }
      />
      <SharingOverview key={refresh} gateway={gateway} />
      <Action title="View access history" onPress={() => open("Activity")} />
    </>
  );
}
