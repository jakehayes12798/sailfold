import React, { useState } from "react";
import { View } from "react-native";
import { Results } from "./Results";
import { Action, Label } from "./ui";
import { history } from "@sailfold/shared/history";
import { AppEvents } from "./AppEvents";
import { CareActivity } from "./CareActivity";
import { eventFromRoute } from "./notificationRoute";
import type { Screen } from "./Workspace";

export function Activity(screen: Screen) {
  const hasFeed = screen.gateway.has("list_activity_events");
  const hasHistory = screen.gateway.has("get_health_access_log");
  const event = eventFromRoute(screen.detail);
  if (event)
    return hasFeed ? (
      <CareActivity {...screen} event={event} />
    ) : (
      <Label kind="alert">
        This reminder can’t be shown because care activity isn’t available to
        your account. Ask your home server operator to check your access.
      </Label>
    );
  const hasApps = screen.gateway.has("list_webhook_events");
  if (!hasFeed && !hasHistory && !hasApps)
    return (
      <Label>
        No activity sources are available. Ask your home server operator to
        check your access.
      </Label>
    );
  return (
    <>
      {hasFeed && <CareActivity {...screen} />}
      {hasApps && <AppEvents gateway={screen.gateway} />}
      {hasHistory && <HealthAccessHistory {...screen} />}
    </>
  );
}

function HealthAccessHistory({ gateway, open }: Screen) {
  const [denials, setDenials] = useState(false);
  return (
    <>
      <Label>
        Health record access for you and children under your guardianship. The
        most recent 50 events appear first.
      </Label>
      <View style={{ flexDirection: "row", flexWrap: "wrap", gap: 8 }}>
        <Action
          title="All events"
          selected={!denials}
          onPress={() => setDenials(false)}
        />
        <Action
          title="Denied attempts"
          selected={denials}
          onPress={() => setDenials(true)}
        />
      </View>
      <Results
        gateway={gateway}
        tool="get_health_access_log"
        args={{ limit: 50 }}
        title="Health access history"
        project={(data) => history(data, denials)}
        emptyMessage={
          denials
            ? "No denied attempts in the latest 50 access events."
            : "No Health access events to show."
        }
        filterable
        limit={10}
      />
      <Action
        title="Review sharing"
        onPress={() => open("Household", "Sharing")}
      />
    </>
  );
}
