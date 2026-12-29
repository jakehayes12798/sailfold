import React, { useEffect, useState } from "react";
import { message, type Gateway } from "./gateway";
import { photoPeople, type PhotoPerson } from "@sailfold/shared/people";
import { ProfilePhoto } from "./ProfilePhoto";
import { Action, Card, Label } from "./ui";
import { useScreenSession } from "./workspaceState";

/**
 * The profile photo of each person the member may see. The list stays up while it reloads, because a reload that unmounted a
 * card would drop the photo just chosen in the picker. A list that fails to load is cleared.
 */
export function PeoplePhotos({ gateway }: { gateway: Gateway }) {
  const { ready, revision } = useScreenSession();
  const [refresh, setRefresh] = useState(0);
  const [people, setPeople] = useState<PhotoPerson[]>();
  const [error, setError] = useState("");

  useEffect(() => {
    if (!ready) return;
    let current = true;
    setError("");
    gateway
      .call("list_health_people")
      .then((data) => {
        if (current) setPeople(photoPeople(data));
      })
      .catch((reason) => {
        if (!current) return;
        setPeople(undefined);
        setError("The people in your household could not load. " + message(reason));
      });
    return () => {
      current = false;
    };
  }, [gateway, ready, revision, refresh]);

  if (!gateway.has("list_health_people") || !gateway.has("list_attachments"))
    return (
      <Label>
        Profile photos aren’t available with your current access. Ask your home
        server operator for help.
      </Label>
    );
  return (
    <>
      {!!error && <Label kind="alert">{error}</Label>}
      {!error && !people && <Label kind="status">Loading your household…</Label>}
      {people && !people.length && (
        <Label>
          Your sign-in is not linked to a person yet. Ask your home server
          operator to link it.
        </Label>
      )}
      {people?.map((person) => (
        <Card key={person.id}>
          <Label kind="heading">{person.name}</Label>
          {!!person.relationship && <Label>{person.relationship}</Label>}
          <ProfilePhoto
            gateway={gateway}
            subjectId={person.id}
            name={person.name}
            canManage={person.canManage}
            refreshToken={refresh}
          />
        </Card>
      ))}
      <Action
        title={error ? "Try again" : "Refresh"}
        accessibilityLabel={error ? "Try loading your household again" : "Refresh your household"}
        disabled={!ready}
        onPress={() => setRefresh((value) => value + 1)}
      />
    </>
  );
}
