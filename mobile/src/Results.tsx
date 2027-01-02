import React, { useEffect, useRef, useState } from "react";
import { View } from "react-native";
import { loadQuery, matchesResult, type Snapshot } from "@sailfold/shared/query";
import type { Level } from "@sailfold/shared/petCare";
import { useCareWrites } from "./careWrites";
import { PictureCard } from "./PictureCard";
import { type Arguments, type Gateway, message } from "./gateway";
import { Action, Card, Field, Label, usePalette } from "./ui";
import { useScreenSession } from "./workspaceState";

export type Item = {
  title: string;
  detail: string;
  value?: string;
  /** A decorative mark beside the title; the title carries the meaning for a screen reader. */
  icon?: React.ReactNode;
  /** True when `value` warns that the row is not a fact. */
  flagged?: boolean;
  action?: React.ReactNode;
  /** The pet a row shows. A picture card is keyed by it, so filtering cannot hand one pet's photo to another. */
  petId?: string;
  /** Shows the row as its own card; names the picture when there is no photo. */
  picture?: string;
  /** Loads the picture card's photo, when there is one. */
  loadPicture?: () => Promise<string | undefined>;
  /** Makes a picture card one button. */
  onPress?: () => void;
  /** How urgent a picture card's care is, and the words for it. */
  level?: Level;
  due?: string;
};
type Props = {
  gateway: Gateway;
  tool: string;
  title: string;
  args?: Arguments;
  emptyMessage?: string;
  project: (data: unknown) => Item[];
  limit?: number;
  filterable?: boolean;
  refreshToken?: number;
  retainOnRefresh?: boolean;
  visible?: boolean;
  onSettled?: () => void;
  /** Hands up the loaded answer, or undefined while there is none to rely on. */
  onData?: (data: unknown) => void;
  children?: React.ReactNode;
};

export function Results(props: Props) {
  const key = JSON.stringify([props.tool, props.args]);
  return props.gateway.has(props.tool) ? <Query key={key} {...props} /> : null;
}

function Query({
  gateway,
  tool,
  title,
  args,
  emptyMessage = "No records are available in this view.",
  project,
  limit,
  filterable,
  children,
  refreshToken = 0,
  retainOnRefresh = true,
  visible = true,
  onSettled,
  onData,
}: Props) {
  const c = usePalette();
  const { ready, revision } = useScreenSession();
  const [filter, setFilter] = useState("");
  const [refresh, setRefresh] = useState(0);
  const [expanded, setExpanded] = useState(false);
  const [snapshot, setSnapshot] = useState<
    Snapshot<unknown> & { revision: number; refreshToken: number }
  >({ error: "", revision: -1, refreshToken: -1 });
  const latest = useRef(snapshot);
  const writes = useCareWrites();
  // Only the pet care list changes when care is marked done on another screen.
  const care = tool === "get_upcoming_due" ? writes : 0;
  // The load a press asked for, so an automatic one does not show the button as working.
  const [pressed, setPressed] = useState<{
    revision: number; refresh: number; token: number; care: number; gateway: Gateway;
  }>();
  const completed = useRef<
    | { revision: number; refresh: number; token: number; care: number; gateway: Gateway }
    | undefined
  >(undefined);
  const settled = useRef(onSettled);
  settled.current = onSettled;
  const active = ready && visible;

  useEffect(() => {
    if (!active) return;
    const last = completed.current;
    if (
      last?.revision === revision &&
      last.refresh === refresh &&
      last.token === refreshToken &&
      last.care === care &&
      last.gateway === gateway
    )
      return;
    const previous =
      retainOnRefresh &&
      latest.current.revision === revision &&
      last?.gateway === gateway
        ? latest.current
        : { error: "" };
    return loadQuery(
      () => gateway.call(tool, args),
      (data) => [data],
      (next) => {
        latest.current = { ...next, revision, refreshToken };
        setSnapshot(latest.current);
        if (!next.loading) {
          completed.current = {
            revision,
            refresh,
            token: refreshToken,
            care,
            gateway,
          };
          settled.current?.();
        }
      },
      previous,
    );
  }, [active, gateway, refresh, revision, refreshToken, retainOnRefresh, care]);

  const current =
    snapshot.revision === revision &&
    (retainOnRefresh || snapshot.refreshToken === refreshToken)
      ? snapshot
      : undefined;
  let items: Item[] | undefined;
  let error = current?.error;
  try {
    if (current?.items) items = project(current.items[0]);
  } catch (reason) {
    error = message(reason);
  }
  const loading = !error && (!items || current?.loading);
  const answer = error ? undefined : current?.items?.[0];
  useEffect(() => onData?.(answer), [answer]);
  const matching = items?.filter((item) => matchesResult(item, filter));
  const shown = matching?.slice(0, expanded ? undefined : limit);

  return (
    <View
      style={{ display: visible ? "flex" : "none" }}
      importantForAccessibility={visible ? "auto" : "no-hide-descendants"}
      accessibilityElementsHidden={!visible}
    >
      <Card>
        <Label kind="heading">{title}</Label>
        {error ? (
          <Label kind="alert">
            {title} couldn’t load. {error}
          </Label>
        ) : loading ? (
          <Label kind="status">
            {items ? "Refreshing " : "Loading "}
            {title}…
          </Label>
        ) : (
          current?.checkedAt && (
            <Label kind="caption">
              Checked {new Date(current.checkedAt).toLocaleTimeString()}
            </Label>
          )
        )}
        {filterable && (
          <>
            <Field
              label={"Filter " + title}
              value={filter}
              onChangeText={setFilter}
              autoCorrect={false}
            />
            {!!filter && (
              <Action
                title="Clear filter"
                accessibilityLabel={"Clear filter for " + title}
                onPress={() => setFilter("")}
              />
            )}
            {items && (
              <Label kind="caption">
                Searching {items.length} loaded{" "}
                {items.length === 1 ? "record" : "records"}.
              </Label>
            )}
          </>
        )}
        {items && !matching?.length && (
          <Label kind="status">
            {items.length
              ? "No matching records. Clear the filter to see all loaded records."
              : emptyMessage}
          </Label>
        )}
        {shown?.map((row, index) =>
          row.picture ? (
            <PictureCard
              key={row.petId ?? index}
              title={row.title}
              detail={row.detail}
              placeholder={row.picture}
              load={row.loadPicture}
              onPress={row.onPress}
              level={row.level}
              due={row.due}
            />
          ) : (
            <View
              key={index}
              style={{
                gap: 4,
                borderTopWidth: 1,
                borderColor: c.line,
                paddingVertical: 9,
              }}
            >
              {row.icon ? (
                <View style={{ flexDirection: "row", alignItems: "center", gap: 10 }}>
                  <View accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
                    {row.icon}
                  </View>
                  <View style={{ flexShrink: 1 }}>
                    <Label kind="subheading">{row.title}</Label>
                  </View>
                </View>
              ) : (
                <Label kind="subheading">{row.title}</Label>
              )}
              {!!row.value && (
                <Label kind={row.flagged ? "warning" : "figure"}>{row.value}</Label>
              )}
              {!!row.detail && <Label>{row.detail}</Label>}
              {row.action}
            </View>
          ),
        )}
        {!!limit && !!matching && matching.length > limit && (
          <Action
            title={
              expanded ? "Show less" : "Show all (" + matching.length + ")"
            }
            expanded={expanded}
            onPress={() => setExpanded(!expanded)}
          />
        )}
        {children}
        <Action
          title={error ? "Try again" : "Refresh"}
          accessibilityLabel={
            (error ? "Try loading " : "Refresh ") +
            title +
            (error ? " again" : "")
          }
          disabled={!!loading}
          busy={
            !!loading &&
            pressed?.revision === revision &&
            pressed.refresh === refresh &&
            pressed.token === refreshToken &&
            pressed.care === care &&
            pressed.gateway === gateway &&
            (items ? "Refreshing…" : "Loading…")
          }
          onPress={() => {
            setPressed({ revision, refresh: refresh + 1, token: refreshToken, care, gateway });
            setRefresh(refresh + 1);
          }}
        />
      </Card>
    </View>
  );
}
