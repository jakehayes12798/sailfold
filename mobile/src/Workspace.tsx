import React, { useEffect, useLayoutEffect, useRef, useState } from "react";
import {
  AppState,
  BackHandler,
  Pressable,
  ScrollView,
  Text,
  View,
  useWindowDimensions,
} from "react-native";
import { Activity as Pulse, House, LayoutGrid, MessageCircle, Users } from "./icons";
import { Mark } from "./Mark";
import { type } from "./type";
import type { Gateway } from "./gateway";
import {
  back,
  destination,
  follow,
  initial,
  navigate,
  tabs,
  type Navigation,
  type Tab,
} from "./navigation";
import { ScreenSession } from "./workspaceState";
import { pushDevice } from "./push";
import { followToken, syncPush } from "./pushState";
import { safeErrorCode } from "./session";
import { Action, Label, usePalette } from "./ui";
import { Ask } from "./Ask";
import { Household } from "./Household";
import { Activity } from "./Activity";
import { Home } from "./Home";
import { Lenses } from "./Lenses";
import { Settings, type SettingsProps } from "./Settings";
import { Sail } from "./Sail";
import { stopLocationCollection } from "./locationCollector";

const icons: Record<Tab, typeof House> = {
  Home: House,
  Lenses: LayoutGrid,
  Ask: MessageCircle,
  Activity: Pulse,
  Household: Users,
};
export type WorkspaceProps = {
  gateway: Gateway;
  member: string;
  revision: number;
  ready: boolean;
  logout: () => void;
  /** Signs out this device after `revoke` confirms that the home server removed its session. */
  signOutDevice?: (revoke: () => Promise<void>) => void;
  settings: SettingsProps;
  initialNavigation?: Navigation;
  onNavigationChange?: (state: Navigation) => void;
  notification?: string;
  onNotificationOpened?: () => void;
};
export type Screen = {
  gateway: Gateway;
  member?: string;
  tab: Tab;
  detail?: string;
  open: (tab: Tab, detail?: string) => void;
  scrollToTop?: () => void;
  signOut?: (revoke: () => Promise<void>) => void;
};
const Screens = { Ask, Household, Activity, Home, Lenses };
/** Screens with no header of their own get the plain sail. */
const plain: Partial<Record<Tab, string>> = {
  Ask: "Answers from the records you can see",
  Activity: "Reminders, approvals and record access",
  Household: "The people and pets you share with",
};
type Route = Pick<Screen, "tab" | "detail">;
const routeKey = (route: Route) => route.tab + ":" + (route.detail ?? "");

function Page({
  visible,
  revision,
  screen,
}: {
  visible: boolean;
  revision: number;
  screen: Screen;
}) {
  const scroll = useRef<React.ComponentRef<typeof ScrollView>>(null);
  const position = useRef(0);
  const restore = useRef<number | undefined>(undefined);
  const viewport = useRef(0);
  const content = useRef(0);

  function restorePosition() {
    if (
      restore.current === undefined ||
      content.current - viewport.current < restore.current
    )
      return;
    scroll.current?.scrollTo({ y: restore.current, animated: false });
    restore.current = undefined;
  }

  useLayoutEffect(() => {
    if (!visible || !position.current) return;
    restore.current = position.current;
    const frame = requestAnimationFrame(restorePosition);
    return () => cancelAnimationFrame(frame);
  }, [visible, revision]);
  const Content = Screens[screen.tab];
  return (
    <ScreenSession.Provider value={{ ready: visible, revision }}>
      <ScrollView
        ref={scroll}
        style={{ flex: 1, display: visible ? "flex" : "none" }}
        importantForAccessibility={visible ? "auto" : "no-hide-descendants"}
        accessibilityElementsHidden={!visible}
        onLayout={(event) => {
          viewport.current = event.nativeEvent.layout.height;
        }}
        onContentSizeChange={(_, height) => {
          content.current = height;
          if (visible) restorePosition();
        }}
        onScrollBeginDrag={() => {
          restore.current = undefined;
        }}
        onScroll={(event) => {
          if (visible && restore.current === undefined)
            position.current = event.nativeEvent.contentOffset.y;
        }}
        scrollEventThrottle={16}
        keyboardShouldPersistTaps="handled"
        contentContainerStyle={{
          width: "100%",
          maxWidth: 730,
          alignSelf: "center",
          padding: 16,
          gap: 14,
          paddingBottom: 32,
        }}
      >
        {screen.tab in plain && (
          <Sail
            title={destination({ tab: screen.tab, detail: { [screen.tab]: screen.detail } })}
            context={plain[screen.tab]}
          />
        )}
        <Content
          {...screen}
          scrollToTop={() => {
            restore.current = undefined;
            position.current = 0;
            scroll.current?.scrollTo({ y: 0, animated: false });
          }}
        />
      </ScrollView>
    </ScreenSession.Provider>
  );
}

function route(state: Navigation): Route {
  return { tab: state.tab, detail: state.detail[state.tab] || undefined };
}

export function Workspace({
  gateway,
  member,
  revision,
  ready,
  logout,
  signOutDevice,
  settings,
  initialNavigation = initial,
  onNavigationChange,
  notification,
  onNotificationOpened,
}: WorkspaceProps) {
  const [state, setState] = useState(initialNavigation);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [visited, setVisited] = useState<Route[]>([]);
  const c = usePalette();
  const { width, fontScale } = useWindowDimensions();
  const current = route(state);
  const key = routeKey(current);
  const previous = back(state);
  const wrapped = width / fontScale < 345;
  const groups = wrapped ? [tabs.slice(0, 3), tabs.slice(3)] : [tabs];

  useEffect(() => onNavigationChange?.(state), [onNavigationChange, state]);
  useEffect(() => {
    const subscription = AppState.addEventListener("change", (state) => {
      if (state !== "active") void stopLocationCollection(true).catch(() => undefined);
    });
    return () => {
      subscription.remove();
      void stopLocationCollection().catch(() => undefined);
    };
  }, [gateway, member]);

  useEffect(() => {
    setVisited((routes) =>
      routes.some((item) => routeKey(item) === key)
        ? routes
        : [...routes, current],
    );
  }, [key]);

  function open(tab: Tab, detail?: string) {
    setState((before) => follow(before, tab, detail));
  }

  // A tapped notification waits here until the session is checked and the screen is shown.
  useEffect(() => {
    if (!ready || !notification) return;
    setSettingsOpen(false);
    open("Activity", notification);
    onNotificationOpened?.();
  }, [ready, notification]);

  // Keeps the Gateway's token and permission state current after sign-in and each resume.
  useEffect(() => {
    if (!ready || !pushDevice) return;
    const failed = (error: unknown) =>
      console.warn("Sailfold push diagnostic", {
        operation: "enroll",
        code: safeErrorCode(error),
      });
    void syncPush(gateway, pushDevice).catch(failed);
    return followToken(gateway, pushDevice, failed);
  }, [gateway, ready, revision]);

  useEffect(() => {
    if (!ready) return;
    const handler = BackHandler.addEventListener("hardwareBackPress", () => {
      if (settingsOpen) {
        setSettingsOpen(false);
        return true;
      }
      if (!previous) return false;
      setState(previous);
      return true;
    });
    return () => handler.remove();
  }, [previous, ready, settingsOpen]);

  const pages = visited.some((item) => routeKey(item) === key)
    ? visited
    : [...visited, current];
  return (
    <View
      style={{
        flex: 1,
        display: ready ? "flex" : "none",
        backgroundColor: c.canvas,
      }}
      importantForAccessibility={ready ? "auto" : "no-hide-descendants"}
      accessibilityElementsHidden={!ready}
    >
      <View
        style={{
          borderBottomWidth: 1,
          borderColor: c.line,
          paddingHorizontal: 16,
          paddingVertical: 4,
        }}
      >
        <View
          style={{
            flexDirection: "row",
            alignItems: "center",
            flexWrap: "wrap",
            columnGap: 8,
          }}
        >
          <Pressable
            accessibilityRole="button"
            accessibilityLabel="Settings"
            accessibilityState={{ expanded: settingsOpen }}
            onPress={() => setSettingsOpen(true)}
            style={{ minHeight: 48, minWidth: 48, justifyContent: "center", alignItems: "center" }}
          >
            <Mark size={32} />
          </Pressable>
          <View style={{ flexGrow: 1, flexShrink: 1 }}>
            {settingsOpen && <Label kind="title">Settings</Label>}
          </View>
          {gateway.has("list_connected_services") && (
            <Action
              title="Services"
              onPress={() => {
                setSettingsOpen(false);
                open("Household", "Services");
              }}
            />
          )}
          <Action title="Sign out" onPress={logout} />
        </View>
        {settingsOpen && (
          <Action
            title={"‹ Back to " + destination(state)}
            accessibilityLabel={"Back to " + destination(state)}
            onPress={() => setSettingsOpen(false)}
          />
        )}
        {!settingsOpen && !!previous && (state.source || current.detail) && (
          <Action
            title={"‹ Back to " + destination(previous)}
            accessibilityLabel={"Back to " + destination(previous)}
            onPress={() => setState(previous)}
          />
        )}
      </View>
      {pages.map((page) => (
        <Page
          key={routeKey(page)}
          visible={ready && !settingsOpen && routeKey(page) === key}
          revision={revision}
          screen={{ ...page, gateway, member, open, signOut: signOutDevice }}
        />
      ))}
      {settingsOpen ? <Settings {...settings} /> : <View
        accessibilityRole="tablist"
        style={{
          borderTopWidth: 1,
          borderColor: c.line,
          backgroundColor: c.surface,
        }}
      >
        {groups.map((group) => (
          <View key={group[0]} style={{ flexDirection: "row" }}>
            {group.map((name) => {
              const selected = current.tab === name;
              const color = selected ? c.accent : c.muted;
              const Icon = icons[name];
              return (
                <Pressable
                  key={name}
                  accessibilityRole="tab"
                  accessibilityLabel={name}
                  accessibilityState={{ selected }}
                  onPress={() => setState((before) => navigate(before, name))}
                  style={({ pressed }) => ({
                    minHeight: 48,
                    minWidth: 48,
                    flex: 1,
                    paddingVertical: 5,
                    paddingHorizontal: 3,
                    gap: 2,
                    alignItems: "center",
                    justifyContent: "center",
                    borderTopWidth: 2,
                    borderTopColor: selected ? c.accent : "transparent",
                    backgroundColor: selected || pressed ? c.accentSoft : c.surface,
                  })}
                >
                  {!wrapped && <Icon size={22} strokeWidth={1.7} color={color} />}
                  <Text
                    style={[type.small, { textAlign: "center", fontWeight: selected ? "600" : "400", color }]}
                  >
                    {name}
                  </Text>
                </Pressable>
              );
            })}
          </View>
        ))}
      </View>}
    </View>
  );
}
