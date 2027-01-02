import { MonitorSignal } from "./Authority";
import React, { useEffect, useRef, useState } from "react";
import { View } from "react-native";
import { dashboard, people, pinnedFirst } from "@sailfold/shared/dashboard";
import { Results } from "./Results";
import { comingUp, needsHeading, needsYou, urgentTool } from "@sailfold/shared/attention";
import { Sail } from "./Sail";
import { Label, Action } from "./ui";
import { loadPin, pinFailure, storePin } from "./preferences";
import { safeErrorCode } from "./session";
import type { Screen } from "./Workspace";
import { useScreenSession } from "./workspaceState";

/**
 * Greets the signed-in person with the name the Gateway has for them. The name is held only here, for this
 * gateway session, so sign-out and account switching leave nothing behind.
 */
function Greeting({ gateway }: Pick<Screen, "gateway">) {
  const { ready, revision } = useScreenSession();
  const [answer, setAnswer] = useState<{
    gateway: Screen["gateway"];
    name: string;
  }>();

  useEffect(() => {
    if (!ready) return;
    let active = true;
    void (async () => {
      let name = "";
      try {
        if (gateway.has("get_my_first_name")) {
          const result = await gateway.call("get_my_first_name");
          const value = (result as { firstName?: unknown } | null)?.firstName;
          if (typeof value === "string") name = value.trim();
        }
      } catch (error) {
        // The greeting is optional: the neutral one is shown and Home stays usable.
        console.warn("Sailfold greeting diagnostic", {
          operation: "load",
          code: safeErrorCode(error),
        });
      }
      if (active) setAnswer({ gateway, name });
    })();
    return () => {
      active = false;
    };
  }, [gateway, ready, revision]);

  // Nothing until the answer arrives, so a screen reader hears one greeting, not a neutral one then a named one.
  if (answer?.gateway !== gateway) return null;
  return (
    <Label kind="heading">
      {answer.name ? `Hello, ${answer.name}` : "Hello"}
    </Label>
  );
}

export function Home({ gateway, member, open }: Screen) {
  const [household, setHousehold] = useState(false);
  const [pins, setPins] = useState<
    Partial<Record<"personal" | "household", string>>
  >({});
  const [warning, setWarning] = useState("");
  // The card whose pin is being saved, so only its button shows as working.
  const [saving, setSaving] = useState<string>();
  const pending = useRef(false);
  const perspective = household ? "household" : "personal";
  const first = pins[perspective];
  const cards = pinnedFirst(dashboard(gateway, household), first);
  const urgent = cards.find((card) => card.tool === urgentTool[perspective]);
  const [reminders, setReminders] = useState<{ tool: string; data: unknown }>();
  // Nothing is called urgent or clear until the reminders are known.
  let due: ReturnType<typeof needsYou> | undefined;
  try {
    if (urgent && reminders?.tool === urgent.tool && reminders.data !== undefined)
      due = needsYou(reminders.data, new Date());
  } catch {
    due = undefined; // The list below shows what is wrong with the same answer.
  }

  useEffect(() => {
    if (!member) return;
    let active = true;
    void Promise.all([loadPin(member, false), loadPin(member, true)]).then(
      ([personal, householdPin]) => {
        if (active) setPins({ personal, household: householdPin });
      },
      (error) => {
        if (active) {
          setPins({ personal: "", household: "" });
          setWarning(pinFailure(error, "load"));
        }
      },
    );
    return () => {
      active = false;
    };
  }, [member]);

  async function pin(tool: string) {
    if (!member || pending.current) return;
    const next = first === tool ? "" : tool;
    pending.current = true;
    setSaving(tool);
    setWarning("");
    try {
      await storePin(member, household, next);
      setPins((previous) => ({ ...previous, [perspective]: next }));
    } catch (error) {
      setWarning(pinFailure(error, "save"));
    } finally {
      pending.current = false;
      setSaving(undefined);
    }
  }

  return (
    <>
      <Greeting gateway={gateway} />
      <View style={{ flexDirection: "row", flexWrap: "wrap", gap: 8 }}>
        <Action
          title="Personal"
          selected={!household}
          onPress={() => setHousehold(false)}
        />
        <Action
          title="Household overview"
          selected={household}
          onPress={() => setHousehold(true)}
        />
      </View>
      <Sail
        title="Today"
        context={
          household
            ? "People and pets you can see with your current access."
            : "Your upcoming reminders and latest account snapshots."
        }
        heading={due && needsHeading(due.length)}
        needs={due?.slice(0, 3).map((item) => ({ ...item, key: item.item + item.who + item.dueOn }))}
        more={due && Math.max(0, due.length - 3)}
      >
        {urgent && due && (
          <Action
            title="Open reminders"
            accessibilityLabel={"Open " + urgent.lens + " reminders"}
            secondary
            onPress={() => open("Lenses", urgent.lens)}
          />
        )}
      </Sail>
      {!household && (
        <MonitorSignal
          gateway={gateway}
          review={() => open("Household", "Automation")}
        />
      )}
      {!!warning && <Label kind="alert">{warning}</Label>}
      {!cards.length && (
        <Label>
          There are no {perspective} dashboard cards with your current access.
        </Label>
      )}
      {!cards.length && (
        <Action title="Browse Lenses" primary onPress={() => open("Lenses")} />
      )}
      {cards.map((card) => (
        <Results
          key={card.tool}
          {...(card === urgent ? comingUp(card, new Date()) : card)}
          gateway={gateway}
          limit={3}
          title={card.title}
          {...(card === urgent && {
            // What is already due is listed in the header, so this list holds only what is ahead.
            onData: (data: unknown) => setReminders({ tool: card.tool, data }),
          })}
        >
          {first === card.tool && (
            <Label kind="caption">Pinned to the top</Label>
          )}
          <Action
            title={people.includes(card) ? "View sharing" : "Open " + card.lens}
            secondary
            onPress={() =>
              people.includes(card)
                ? open("Household", "Sharing")
                : open("Lenses", card.lens)
            }
          />
          {!!member && (cards.length > 1 || first === card.tool) && (
            <Action
              title={first === card.tool ? "Unpin this card" : "Pin to top"}
              busy={saving === card.tool && "Saving pin…"}
              accessibilityLabel={
                (first === card.tool ? "Unpin " : "Pin ") + card.title
              }
              disabled={saving !== undefined || first === undefined}
              onPress={() => pin(card.tool)}
            />
          )}
        </Results>
      ))}
    </>
  );
}
