import React, { useState } from "react";
import { type Gateway } from "./gateway";
import { connections, healthPortals } from "@sailfold/shared/handoffs";
import { Handoff, type HandoffTarget } from "./Handoff";
import { canApprove } from "@sailfold/shared/actions";
import {
  bankConfirmHint,
  bankDisconnectText,
  bankPrepareHint,
  confirmBankDisconnect,
  prepareBankDisconnect,
} from "@sailfold/shared/bankConnections";
import {
  confirmHealthDisconnect,
  healthConfirmHint,
  healthDisconnectText,
  healthPrepareHint,
  prepareHealthDisconnect,
} from "@sailfold/shared/healthConnections";
import { Disconnect, type Disconnection } from "./Disconnect";
import { Results } from "./Results";
import { AppEventSetup } from "./AppEventSetup";
import { Action, Label } from "./ui";

type Flow = HandoffTarget & { title: string };

const bankDisconnection: Disconnection = {
  prepare: prepareBankDisconnect,
  confirm: confirmBankDisconnect,
  text: bankDisconnectText,
  prepareHint: bankPrepareHint,
  confirmHint: bankConfirmHint,
};
const healthDisconnection: Disconnection = {
  prepare: prepareHealthDisconnect,
  confirm: confirmHealthDisconnect,
  text: healthDisconnectText,
  prepareHint: healthPrepareHint,
  confirmHint: healthConfirmHint,
};

export function Integrations({
  gateway,
  scrollToTop,
}: {
  gateway: Gateway;
  scrollToTop?: () => void;
}) {
  const [flow, setFlow] = useState<Flow>();
  const [checked, setChecked] = useState(0);
  const [removing, setRemoving] = useState<{ kind: Disconnection; target: string; name: string }>();
  const [result, setResult] = useState("");
  const canStartBank = gateway.has("start_plaid_link");
  const canReadBank = gateway.has("list_plaid_connections");
  const canReadHealth = gateway.has("list_health_providers");
  const canStartPortal =
    canReadHealth &&
    gateway.has("start_health_connection") &&
    gateway.has("list_connectable_health_systems");

  function start(next: Flow) {
    setFlow(next);
    scrollToTop?.();
  }

  // One Disconnect button for either kind of connection, offered only to an account that can approve.
  function disconnectAction(kind: Disconnection, row: { disconnect: string; title: string }) {
    return row.disconnect && canApprove(gateway) && !flow ? (
      <Action
        title={"Disconnect " + row.title}
        onPress={() => {
          setResult("");
          setRemoving({ kind, target: row.disconnect, name: row.title });
          scrollToTop?.();
        }}
      />
    ) : null;
  }

  return (
    <>
      {flow && (
        <Handoff
          key={flow.kind + ":" + flow.title}
          gateway={gateway}
          {...flow}
          initialConfirm
          dismiss={() => setFlow(undefined)}
          onChecked={() => setChecked((count) => count + 1)}
        />
      )}
      {removing && (
        <Disconnect
          key={removing.target}
          gateway={gateway}
          {...removing}
          finish={(outcome) => {
            setRemoving(undefined);
            setResult(outcome ?? "");
            // A confirmation with no answer may still have run, so the list is read again however this ends.
            setChecked((count) => count + 1);
          }}
        />
      )}
      {!!result && <Label kind="status">{result}</Label>}
      {!canReadBank && !canReadHealth && !canStartBank && (
        <Label>
          Connection tools aren’t available with your current access. Ask the
          person who manages your home server for help.
        </Label>
      )}
      {canStartBank && !flow && (
        <Action
          title="Connect a bank"
          primary
          onPress={() => start({ kind: "bank", title: "Connect a bank" })}
        />
      )}
      <Results
        gateway={gateway}
        title="My bank connections"
        tool="list_plaid_connections"
        args={{ person: "me" }}
        refreshToken={checked}
        emptyMessage="No banks are connected for this account."
        project={(data) =>
          connections(data, true, canStartBank, canApprove(gateway)).map((row) => ({
            ...row,
            action: (
              <>
                {row.reconnect && !flow ? (
                  <Action
                    title={"Reconnect " + row.title}
                    onPress={() =>
                      start({
                        kind: "bank",
                        item: row.reconnect,
                        title: "Reconnect " + row.title,
                      })
                    }
                  />
                ) : null}
                {disconnectAction(bankDisconnection, row)}
              </>
            ),
          }))
        }
      />
      <Results
        gateway={gateway}
        title="Authorized Health connections"
        tool="list_health_providers"
        refreshToken={checked}
        emptyMessage="No Health connections are visible with your current access."
        project={(data) =>
          connections(data, false, false, canApprove(gateway)).map((row) => ({
            ...row,
            action: disconnectAction(healthDisconnection, row),
          }))
        }
      />
      {canStartPortal && (
        <Results
          gateway={gateway}
          tool="list_connectable_health_systems"
          title="Patient portal sign-in"
          emptyMessage="No patient portals are available. Ask your home server operator to check the portal setup."
          project={(data) =>
            healthPortals(data).map((portal) => ({
              ...portal,
              detail:
                "Review the access request with your health system in the browser.",
              action: !flow && (
                <Action
                  title={"Sign in to " + portal.title}
                  onPress={() =>
                    start({
                      kind: "portal",
                      portal,
                      title: "Sign in to " + portal.title,
                    })
                  }
                />
              ),
            }))
          }
        />
      )}
      {gateway.has("get_webhook_setup") && <AppEventSetup gateway={gateway} canWrite={gateway.has("add_connected_service")} />}
    </>
  );
}
