import React, { useCallback, useEffect, useRef, useState } from "react";
import { Share, Text } from "react-native";
import {
  webhookIssued,
  webhookSetup,
  type WebhookIssued,
  type WebhookSetup,
} from "@sailfold/shared/webhooks";
import { message, type Gateway } from "./gateway";
import { Action, Card, Label, usePalette } from "./ui";
import { useScreenSession } from "./workspaceState";

/** A value that can be selected and copied, or sent to another app through the share sheet. */
function Copyable({ label, value }: { label: string; value: string }) {
  const c = usePalette();
  return (
    <>
      <Label kind="subheading">{label}</Label>
      <Text selectable style={{ color: c.ink }}>
        {value}
      </Text>
      <Action title="Copy or share" accessibilityLabel={"Copy or share " + label} onPress={() => void Share.share({ message: value })} />
    </>
  );
}

/** Where the household sets up other apps to send events in. */
export function AppEventSetup({ gateway, canWrite }: { gateway: Gateway; canWrite: boolean }) {
  const [setup, setSetup] = useState<WebhookSetup>();
  const [issued, setIssued] = useState<WebhookIssued>();
  const [failure, setFailure] = useState("");
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);
  const sending = useRef(false);
  const { ready, revision } = useScreenSession();

  // Issued values are kept only while the screen is showing.
  useEffect(() => setIssued(undefined), [ready, revision]);

  const load = useCallback(async () => {
    try {
      setSetup(webhookSetup(await gateway.webhookGuide()));
    } catch (error) {
      setFailure(message(error));
    }
  }, [gateway]);
  useEffect(() => void load(), [load]);

  async function issue(replace: boolean) {
    if (sending.current) return;
    sending.current = true;
    setBusy(true);
    setFailure("");
    try {
      setIssued(webhookIssued(await gateway.issueWebhook(replace)));
      setConfirming(false);
    } catch (error) {
      setFailure(message(error));
    } finally {
      sending.current = false;
      setBusy(false);
      // An interrupted request may have issued values, so the state is read again either way.
      await load();
    }
  }

  return (
    <Card>
      <Label kind="heading">Events from your apps</Label>
      <Label>Your own apps can send events here. Sailfold never connects to them.</Label>
      {!!failure && <Label kind="alert">{failure}</Label>}
      {!setup && !failure && <Label kind="status">Loading the webhook setup…</Label>}
      {!setup && !!failure && (
        <Action
          title="Try again"
          onPress={() => {
            setFailure("");
            void load();
          }}
        />
      )}
      {setup && (
        <>
          {setup.steps.map((step, index) => (
            <Label key={step}>{index + 1 + ". " + step}</Label>
          ))}
          <Copyable label="Address" value={issued?.address ?? setup.addressTemplate} />
          {issued && (
            <>
              <Label kind="warning">Copy these now. They are not shown again, and leaving this screen or Sailfold hides them.</Label>
              <Action
                title="Copy or share all"
                onPress={() =>
                  void Share.share({
                    message: [
                      "Address: " + issued.address,
                      "Secret header " + issued.secretHeaderName + ": " + issued.secretHeader,
                      ...(issued.signingSecret ? ["Signing secret: " + issued.signingSecret] : []),
                    ].join("\n"),
                  })
                }
              />
              <Copyable label={"Secret header " + issued.secretHeaderName} value={issued.secretHeader} />
              {!!issued.signingSecret && <Copyable label="Signing secret" value={issued.signingSecret} />}
            </>
          )}
          <Label>
            {`Send either the ${setup.secretHeaderName} header, or ${setup.timestampHeaderName} (seconds since 1970) and ${setup.signatureHeaderName} (sha256= and the hex HMAC-SHA256 of the timestamp, a full stop and the body).`}
          </Label>
          {!setup.signatureAvailable && <Label>This host has no document key, so only the secret header works.</Label>}
          {setup.samples.map((sample, index) => (
            <Copyable key={sample} label={"Sample: " + setup.eventTypes[index]} value={sample} />
          ))}
          {!canWrite ? (
            <Label>Your account cannot issue the address.</Label>
          ) : !setup.configured ? (
            <Action title="Issue address and secrets" primary disabled={busy} busy={busy && "Issuing…"} onPress={() => void issue(false)} />
          ) : confirming ? (
            <>
              <Label kind="warning">Every app using the current values stops working until you give it the new ones.</Label>
              <Action title="Replace them" destructive disabled={busy} busy={busy && "Replacing…"} onPress={() => void issue(true)} />
              <Action title="Cancel" onPress={() => setConfirming(false)} />
            </>
          ) : (
            <Action title="Replace address and secrets" secondary onPress={() => setConfirming(true)} />
          )}
        </>
      )}
    </Card>
  );
}
