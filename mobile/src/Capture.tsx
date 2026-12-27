import React, { useState } from "react";
import { Handoff } from "./Handoff";
import type { Gateway } from "./gateway";
import { availableRoutes, suggestRoute, type CaptureRoute } from "./captureRoutes";
import { Action, Card, Field, Label } from "./ui";

/**
 * Lets a member pick which Lens a document goes to before any upload link is created.
 * A suggestion is only a highlight: the member always chooses, and the chosen Lens is named again before the browser opens.
 */
export function Capture({ gateway }: { gateway: Gateway }) {
  const routes = availableRoutes(gateway);
  const [description, setDescription] = useState("");
  const [chosen, setChosen] = useState<CaptureRoute>();
  if (!routes.length) return null;
  const { suggested, ambiguous } = suggestRoute(routes, description);

  if (chosen)
    return (
      <Card>
        <Label kind="heading">Send to {chosen.lens}</Label>
        <Label>{chosen.summary}</Label>
        <Handoff
          gateway={gateway}
          title={"Upload to " + chosen.lens}
          initialConfirm
          dismiss={() => setChosen(undefined)}
          {...chosen.target}
        />
      </Card>
    );

  return (
    <Card>
      <Label kind="heading">Capture a document</Label>
      <Label>
        Describe the document, then choose the Lens it belongs in. Nothing is
        sent until you choose, and nothing is saved until you review it.
      </Label>
      <Field
        label="What is this document?"
        value={description}
        onChangeText={setDescription}
      />
      {!!description.trim() && ambiguous && (
        <Label kind="status">
          Sailfold can’t tell where this belongs. Choose the destination
          yourself.
        </Label>
      )}
      {routes.map((route) => (
        <Action
          key={route.id}
          title={route.title}
          primary={route === suggested}
          accessibilityLabel={
            (route === suggested ? "Suggested destination. " : "") + route.title
          }
          onPress={() => setChosen(route)}
        />
      ))}
      {!!suggested && <Label kind="caption">Suggested: {suggested.title}</Label>}
    </Card>
  );
}
