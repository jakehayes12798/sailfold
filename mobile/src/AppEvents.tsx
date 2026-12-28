import React from "react";
import { Linking } from "react-native";
import { appEventLabel, appEvents } from "@sailfold/shared/webhooks";
import type { Gateway } from "./gateway";
import { parts, timestamp } from "@sailfold/shared/lensViews";
import { Results } from "./Results";
import { Action } from "./ui";

/** What the household's other apps sent in. Its text comes from those apps. */
export function AppEvents({ gateway }: { gateway: Gateway }) {
  return (
    <Results
      gateway={gateway}
      tool="list_webhook_events"
      args={{ limit: 50 }}
      title="From your apps"
      emptyMessage="No app has sent an event yet. Set one up under Household, Integrations."
      filterable
      limit={10}
      project={(data) =>
        appEvents(data).map((event) => ({
          title: event.title,
          value: appEventLabel(event.type),
          detail: parts(timestamp(event.receivedAt), event.detail),
          action: event.url ? (
            <Action
              title="Open"
              accessibilityLabel={"Open " + event.title}
              onPress={() => void Linking.openURL(event.url)}
            />
          ) : null,
        }))
      }
    />
  );
}
