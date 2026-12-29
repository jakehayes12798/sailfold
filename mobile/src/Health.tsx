import React, { useState } from "react";
import { View } from "react-native";
import { comingUp, needsHeading, needsYou } from "@sailfold/shared/attention";
import { aboutPerson, inWords } from "@sailfold/shared/memberViews";
import { photoPeople, type PhotoPerson } from "@sailfold/shared/people";
import type { View as LensView } from "@sailfold/shared/lensViews";
import { type Gateway, message } from "./gateway";
import { Results, type Item } from "./Results";
import { Sail } from "./Sail";
import { Action, Label } from "./ui";
import { useAnswer } from "./useAnswer";

/** The Health Lens: whose records these are, what is due, then their reminders and records. */
export function Health({
  gateway,
  views,
  decorate,
  children,
}: {
  gateway: Gateway;
  views: LensView[];
  /** Adds what every Lens row may carry, such as its photos button. */
  decorate: (row: Item) => Item;
  children?: React.ReactNode;
}) {
  const answer = useAnswer(gateway, "list_health_people");
  let people: PhotoPerson[] = [];
  let problem = answer.error;
  try {
    if (answer.data !== undefined) people = photoPeople(answer.data);
  } catch (cause) {
    problem = message(cause); // The member's own records still show.
  }
  const [chosen, setChosen] = useState<string>();
  const person = people.find((one) => one.id === chosen) ?? people.find((one) => one.relationship === "you");
  return (
    <>
      {!!problem && (
        <>
          <Label kind="alert">
            The people you can see did not load, so only your own records are shown. {problem}
          </Label>
          <Action title="Try loading people again" secondary onPress={answer.retry} />
        </>
      )}
      {people.length > 1 && (
        <View style={{ flexDirection: "row", flexWrap: "wrap", gap: 8 }}>
          {people.map((one) => (
            <Action
              key={one.id}
              title={one.name}
              accessibilityLabel={"Show " + one.name}
              secondary
              selected={one.id === person?.id}
              onPress={() => setChosen(one.id)}
            />
          ))}
        </View>
      )}
      <For key={person?.id} gateway={gateway} views={views} person={person} decorate={decorate} />
      {children}
    </>
  );
}

function For({
  gateway,
  views,
  person,
  decorate,
}: {
  gateway: Gateway;
  views: LensView[];
  person?: PhotoPerson;
  decorate: (row: Item) => Item;
}) {
  const [reminders, setReminders] = useState<unknown>();
  let due: ReturnType<typeof needsYou> | undefined;
  try {
    if (reminders !== undefined) due = needsYou(reminders, new Date());
  } catch {
    due = undefined; // The list of the same answer says what is wrong with it.
  }
  return (
    <>
      <Sail
        title="Health"
        context={person && person.relationship !== "you" ? person.name + "’s records" : "Your records"}
        heading={due && needsHeading(due.length)}
        needs={due?.map((item) => ({ ...item, key: item.item + item.dueOn, who: "" }))}
      />
      {views.map((view) => {
        const about = aboutPerson(view, person);
        const reminder = view.tool === "get_health_reminders";
        const shown = reminder ? comingUp(about, new Date()) : inWords(about);
        return (
          <Results
            key={view.tool}
            gateway={gateway}
            {...shown}
            {...(reminder && { onData: setReminders })}
            project={(data) => shown.project(data).map(decorate)}
            filterable
            limit={5}
          />
        );
      })}
    </>
  );
}
