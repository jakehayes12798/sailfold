import React, { useEffect, useRef, useState } from "react";
import { Image, Pressable, Text, View } from "react-native";
import { dayName, needsHeading } from "@sailfold/shared/attention";
import { petDetails } from "@sailfold/shared/petDetails";
import { byUrgency, care, careWords, levelOf, pets, switcherSplit, type Care, type Pet } from "@sailfold/shared/petCare";
import { careChanged } from "./careWrites";
import { type Gateway, message } from "./gateway";
import { PictureCard } from "./PictureCard";
import { loadProfilePhoto, ProfilePhoto } from "./ProfilePhoto";
import { RecordPhotos, type PhotoTarget } from "./RecordPhotos";
import { Results } from "./Results";
import { Sail, type Need } from "./Sail";
import { type } from "./type";
import { Action, DecisionModal, Field, Label, usePalette } from "./ui";
import { useAnswer } from "./useAnswer";
import { useScreenSession } from "./workspaceState";

type Props = { gateway: Gateway; open: (petId: string) => void };

const within = { days: 30 };

/** The pets and their open care, read for a header or a list. `known` is false until the reminders are in. */
function useCare(gateway: Gateway) {
  const list = useAnswer(gateway, "list_pets");
  const due = useAnswer(gateway, "get_upcoming_due", within);
  let all: Pet[] = [];
  let reminders: Care[] = [];
  let problem = list.error;
  let dueProblem = due.error;
  try {
    if (list.data !== undefined) all = pets(list.data);
  } catch (cause) {
    problem = message(cause);
  }
  try {
    if (due.data !== undefined) reminders = care(due.data, new Date());
  } catch (cause) {
    dueProblem = message(cause);
  }
  const next = (pet: Pet) => reminders.find((item) => item.petId === pet.id);
  return {
    list,
    due,
    all,
    reminders,
    problem,
    /** Why the reminders cannot be relied on: the request failed or its answer could not be read. */
    dueProblem,
    known: due.data !== undefined && !dueProblem,
    next,
    level: (pet: Pet) => levelOf(next(pet)),
  };
}

/** A reminder is marked done only after a confirmation, because nothing in Sailfold reopens it. */
function MarkDone({
  gateway,
  item,
  pet,
  onDone,
}: {
  gateway: Gateway;
  item: Care;
  pet: string;
  onDone: (said: string) => void;
}) {
  const [asking, setAsking] = useState(false);
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState("");
  const pending = useRef(false);
  const what = item.item + " for " + pet;

  async function done() {
    if (pending.current) return;
    pending.current = true;
    setBusy(true);
    setProblem("");
    try {
      await gateway.call("complete_pet_care_reminder", { id: item.id });
      careChanged();
      setAsking(false);
      onDone(what + " is marked done.");
    } catch (cause) {
      setProblem(what + " was not marked done. " + message(cause));
    } finally {
      pending.current = false;
      setBusy(false);
    }
  }

  return (
    <>
      <Action title="Mark done" accessibilityLabel={"Mark done: " + what} secondary onPress={() => setAsking(true)} />
      {asking && (
        <DecisionModal title="Mark done?" dismiss={() => setAsking(false)} busy={busy}>
          <Label>Mark {what} done? The medical record does not change, and this cannot be undone here.</Label>
          {!!problem && <Label kind="alert">{problem}</Label>}
          <Action title="Cancel" secondary disabled={busy} onPress={() => setAsking(false)} />
          <Action title="Confirm" busy={busy && "Saving…"} primary disabled={busy} onPress={done} />
        </DecisionModal>
      )}
    </>
  );
}

/** A due item for a header, with its Mark done button when the member may write. */
function need(gateway: Gateway, item: Care, pet: string, who: string, onDone: (said: string) => void): Need {
  return {
    key: item.id || item.petId + item.item,
    item: item.item,
    who,
    dueOn: item.dueOn,
    daysOverdue: -item.days,
    action:
      item.id && gateway.has("complete_pet_care_reminder") ? (
        <MarkDone gateway={gateway} item={item} pet={pet} onDone={onDone} />
      ) : undefined,
  };
}

function Problems({ state }: { state: ReturnType<typeof useCare> }) {
  return (
    <>
      {!!state.problem && (
        <>
          <Label kind="alert">Household pets did not load. {state.problem}</Label>
          <Action title="Try loading pets again" secondary onPress={state.list.retry} />
        </>
      )}
      {!!state.dueProblem && (
        <>
          <Label kind="alert">Care reminders did not load. {state.dueProblem}</Label>
          <Action title="Try loading reminders again" secondary onPress={state.due.retry} />
        </>
      )}
      {state.due.offered && state.due.data === undefined && !state.due.error && (
        <Label kind="status">Loading care reminders…</Label>
      )}
    </>
  );
}

/** Every pet at once: what needs the member, then a card each, most urgent first. */
export function Pets({ gateway, open }: Props) {
  const state = useCare(gateway);
  const { ready } = useScreenSession();
  const [said, setSaid] = useState("");
  const [filter, setFilter] = useState("");
  // The order is set when the screen opens, so nothing moves while the member works.
  const order = useRef<string[] | undefined>(undefined);
  useEffect(() => {
    if (!ready) order.current = undefined;
  }, [ready]);
  const { all, reminders, known, next, level } = state;
  if (!order.current && state.list.data !== undefined && (known || !state.due.offered || state.dueProblem))
    order.current = byUrgency(all, reminders).map((pet) => pet.id);
  const place = (pet: Pet) => {
    const at = order.current?.indexOf(pet.id) ?? -1;
    return at < 0 ? Number.MAX_SAFE_INTEGER : at;
  };
  const ordered = [...all].sort((a, b) => place(a) - place(b) || a.name.localeCompare(b.name));
  const named = (item: Care) => all.find((pet) => pet.id === item.petId)?.name ?? "a pet";
  const marked = (text: string) => {
    setSaid(text);
    state.due.retry();
  };
  const needing = reminders.filter((item) => item.days <= 0);
  const matching = ordered.filter((pet) => pet.name.toLowerCase().includes(filter.trim().toLowerCase()));

  return (
    <>
      <Sail
        title="Pets"
        context="Household pets you can see"
        heading={known ? needsHeading(needing.length) : undefined}
        needs={needing.slice(0, 3).map((item) => need(gateway, item, named(item), named(item), marked))}
        more={Math.max(0, needing.length - 3)}
      />
      {!!said && <Label kind="status">{said}</Label>}
      <Problems state={state} />
      {!state.problem && state.list.data === undefined && <Label kind="status">Loading household pets…</Label>}
      {state.list.data !== undefined && !state.problem && !all.length && (
        <Label>No pets yet. Pets added to your household appear here.</Label>
      )}
      {all.length > 12 && <Field label="Find a pet by name" value={filter} onChangeText={setFilter} autoCorrect={false} />}
      {!!all.length && !matching.length && <Label>No pet’s name matches. Clear the search to see them all.</Label>}
      {matching.map((pet) => {
        const item = next(pet);
        const urgency = level(pet);
        return (
          <PictureCard
            key={pet.id}
            title={pet.name}
            detail={pet.detail}
            placeholder="No profile photo"
            level={urgency}
            due={
              !known
                ? undefined
                : item && urgency !== "none"
                  ? careWords(item.days, dayName(item.dueOn)) + ": " + item.item
                  : "Nothing due in 30 days"
            }
            load={
              gateway.has("list_attachments")
                ? () => loadProfilePhoto(gateway, pet.id).then((found) => found?.uri)
                : undefined
            }
            onPress={gateway.has("get_pet_record") ? () => open(pet.id) : undefined}
          />
        );
      })}
      <Action
        title="Refresh"
        accessibilityLabel="Refresh household pets"
        onPress={() => {
          state.list.retry();
          state.due.retry();
        }}
      />
    </>
  );
}

/** A pet in the switcher: its photo, or its initial, with its name and whether it needs the member. */
function Face({ gateway, pet, current, needs, choose }: { gateway: Gateway; pet: Pet; current: boolean; needs: boolean; choose: () => void }) {
  const c = usePalette();
  const [uri, setUri] = useState<string>();
  const { ready, revision } = useScreenSession();
  useEffect(() => {
    if (!ready || !gateway.has("list_attachments")) return;
    let active = true;
    loadProfilePhoto(gateway, pet.id).then(
      (found) => active && setUri(found?.uri),
      // The pet's own page says why its photo cannot be loaded.
      () => {},
    );
    return () => {
      active = false;
      setUri(undefined);
    };
  }, [ready, revision, gateway, pet.id]);
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={needs ? pet.name + ", needs you" : pet.name}
      accessibilityState={{ selected: current }}
      onPress={choose}
      style={{ alignItems: "center", gap: 4, minWidth: 56, minHeight: 48 }}
    >
      <View
        style={{
          width: 48,
          height: 48,
          borderRadius: 24,
          overflow: "hidden",
          alignItems: "center",
          justifyContent: "center",
          backgroundColor: c.accentSoft,
          borderWidth: current ? 3 : 0,
          borderColor: c.accent,
        }}
      >
        {uri ? (
          <Image source={{ uri }} resizeMode="cover" style={{ width: 48, height: 48 }} />
        ) : (
          <Text allowFontScaling={false} style={[type.item, { color: c.accent }]}>
            {pet.name.charAt(0).toUpperCase()}
          </Text>
        )}
      </View>
      <Text style={[type.small, { color: needs ? c.attention : c.ink, fontWeight: current ? "600" : "400" }]}>
        {needs ? "! " + pet.name : pet.name}
      </Text>
    </Pressable>
  );
}

/** One pet: faces to move between them, what is due, then its photo, profile and care. */
export function PetPage({ gateway, petId, open }: Props & { petId: string }) {
  const state = useCare(gateway);
  const [said, setSaid] = useState("");
  const [more, setMore] = useState(false);
  const [photos, setPhotos] = useState<PhotoTarget>();
  const { all, reminders, known, level } = state;
  const ordered = byUrgency(all, reminders);
  const pet = all.find((item) => item.id === petId);
  const mine = reminders.filter((item) => item.petId === petId);
  const { shown, hidden } = switcherSplit(ordered, petId);
  const needs = (one: Pet) => level(one) === "overdue" || level(one) === "today";
  const marked = (text: string) => {
    setSaid(text);
    state.due.retry();
  };
  const face = (one: Pet) => (
    <Face
      key={one.id}
      gateway={gateway}
      pet={one}
      current={one.id === petId}
      needs={needs(one)}
      choose={() => {
        setMore(false);
        if (one.id !== petId) open(one.id);
      }}
    />
  );
  const details = petDetails(petId);

  return (
    <>
      {ordered.length > 1 && (
        <View style={{ flexDirection: "row", flexWrap: "wrap", gap: 12 }}>
          {shown.map(face)}
          {!!hidden.length && (
            <Action
              title={"+" + hidden.length + " more"}
              accessibilityLabel={hidden.length + " more pets" + (hidden.some(needs) ? ", one needs you" : "")}
              secondary
              onPress={() => setMore(true)}
            />
          )}
        </View>
      )}
      {more && (
        <DecisionModal title="Choose a pet" dismiss={() => setMore(false)}>
          <View style={{ flexDirection: "row", flexWrap: "wrap", gap: 12 }}>{hidden.map(face)}</View>
          <Action title="Close" secondary onPress={() => setMore(false)} />
        </DecisionModal>
      )}
      <Sail
        title={pet?.name ?? "Pet"}
        context={pet?.detail}
        heading={!known ? undefined : mine.length ? "Care, in order" : "Nothing is due in the next 30 days"}
        needs={known ? mine.map((item) => need(gateway, item, pet?.name ?? "this pet", "", marked)) : []}
      />
      {!!said && <Label kind="status">{said}</Label>}
      <Problems state={state} />
      {gateway.has("list_attachments") && <ProfilePhoto key={petId} gateway={gateway} subjectId={petId} />}
      <Results
        gateway={gateway}
        {...details}
        project={(data) =>
          details.project(data).map((row) =>
            row.photos && gateway.has("list_attachments")
              ? {
                  ...row,
                  action: (
                    <Action
                      title="Photos and videos"
                      accessibilityLabel={"Photos and videos for " + row.title}
                      onPress={() => setPhotos({ ...row.photos!, title: row.title })}
                    />
                  ),
                }
              : row,
          )
        }
      >
        {!!photos && (
          <RecordPhotos key={photos.recordId} gateway={gateway} target={photos} close={() => setPhotos(undefined)} />
        )}
      </Results>
    </>
  );
}
