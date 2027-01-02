import React, { useRef, useState } from "react";
import { Linking, View } from "react-native";
import {
  blankService,
  connectedServices,
  moveService,
  saveService,
  serviceIcons,
  serviceLink,
  servicePresets,
  serviceWritten,
  toggleService,
  type ConnectedService,
  type ServiceDraft,
  type ServiceIcon,
  type ServiceWrite,
} from "@sailfold/shared/services";
import { message, type Gateway } from "./gateway";
import {
  AppWindow,
  BookOpen,
  ChefHat,
  Film,
  Folder,
  Gamepad2,
  House,
  Image,
  Inbox,
  Music,
  Search,
} from "./icons";
import { Results, type Item } from "./Results";
import { Action, Card, Field, Label, usePalette } from "./ui";

const iconFor: Record<ServiceIcon, typeof AppWindow> = {
  app: AppWindow,
  video: Film,
  requests: Inbox,
  books: BookOpen,
  search: Search,
  recipes: ChefHat,
  games: Gamepad2,
  photos: Image,
  music: Music,
  files: Folder,
  home: House,
};

const row = { flexDirection: "row", flexWrap: "wrap", gap: 8 } as const;

/**
 * The launcher of the household's other apps, and where a member with write access changes the list.
 * An address is handed to the phone, which opens the app that claims it or else the browser.
 */
export function Services({ gateway, scrollToTop }: { gateway: Gateway; scrollToTop?: () => void }) {
  const c = usePalette();
  const [managing, setManaging] = useState(false);
  const [draft, setDraft] = useState<ServiceDraft>(blankService);
  const [problem, setProblem] = useState("");
  const [saved, setSaved] = useState("");
  const [refresh, setRefresh] = useState(0);
  const [busy, setBusy] = useState(false);
  // The button whose write is in progress, so only it shows that it is working.
  const [writing, setWriting] = useState("");
  // State alone lets a second press in before the first redraw.
  const sending = useRef(false);
  const written = useRef(false);
  const canAdd = gateway.has("add_connected_service");
  const canUpdate = gateway.has("update_connected_service");
  const canReorder = gateway.has("reorder_connected_services");
  const canManage = canAdd || canUpdate || canReorder;

  if (!gateway.has("list_connected_services"))
    return (
      <Label>
        Services aren’t available with your current access. Ask your home server operator to update the server or check
        your access.
      </Label>
    );

  /** Buttons stay disabled until the list has been read again, so no press works from the order before a change. */
  function settled() {
    if (!written.current) return;
    written.current = false;
    sending.current = false;
    setBusy(false);
  }

  async function send(write: ServiceWrite, from: string) {
    if (sending.current) return false;
    sending.current = true;
    setWriting(from);
    setBusy(true);
    setProblem("");
    setSaved("");
    try {
      setSaved(serviceWritten(await gateway.call(write.tool, write.args), write));
      return true;
    } catch (error) {
      setProblem(message(error));
      return false;
    } finally {
      written.current = true;
      setRefresh((count) => count + 1);
    }
  }

  async function save() {
    if (!draft.name.trim()) {
      setSaved("");
      setProblem("The service has no name. Enter the name to show in the launcher, then save again.");
      return;
    }
    if (await send(saveService(draft), "save")) setDraft(blankService);
  }

  async function launch(service: ConnectedService, address: string) {
    setProblem("");
    setSaved("");
    try {
      await Linking.openURL(address);
    } catch (error) {
      setProblem(
        `${service.name} couldn’t be opened: ${error instanceof Error ? error.message : String(error)} Check that this phone has a web browser and that the saved address is correct.`,
      );
    }
  }

  function glyph(icon: ServiceIcon) {
    const Glyph = iconFor[icon];
    return <Glyph size={24} strokeWidth={1.7} color={c.accent} />;
  }

  function launcher(services: ConnectedService[]): Item[] {
    return services
      .filter((service) => service.enabled)
      .map((service) => {
        const address = serviceLink(service.url);
        return {
          title: service.name,
          icon: glyph(service.icon),
          detail: [
            service.subtitle,
            address ? "" : service.url ? "The saved address is not a web address" : "No address yet",
          ]
            .filter(Boolean)
            .join(" · "),
          action: address ? (
            <Action
              title="Open"
              accessibilityLabel={"Open " + service.name}
              secondary
              onPress={() => void launch(service, address)}
            />
          ) : null,
        };
      });
  }

  function manager(services: ConnectedService[]): Item[] {
    return services.map((service, index) => ({
      title: service.name,
      icon: glyph(service.icon),
      detail: [service.subtitle, service.url || "No address yet", service.enabled ? "" : "Hidden from the launcher"]
        .filter(Boolean)
        .join(" · "),
      action: (
        <View style={row}>
          {canReorder && (
            <>
              <Action
                title="Up"
                accessibilityLabel={`Move ${service.name} up`}
                disabled={busy || index === 0}
                busy={busy && writing === "up" + service.id && "Moving…"}
                onPress={() => void send(moveService(services, index, -1), "up" + service.id)}
              />
              <Action
                title="Down"
                accessibilityLabel={`Move ${service.name} down`}
                disabled={busy || index === services.length - 1}
                busy={busy && writing === "down" + service.id && "Moving…"}
                onPress={() => void send(moveService(services, index, 1), "down" + service.id)}
              />
            </>
          )}
          {canUpdate && (
            <>
              <Action
                title="Edit"
                accessibilityLabel={"Edit " + service.name}
                disabled={busy}
                onPress={() => {
                  const { id, name, subtitle, url, icon } = service;
                  setDraft({ id, name, subtitle, url, icon });
                  setProblem("");
                  setSaved("");
                  scrollToTop?.();
                }}
              />
              <Action
                title={service.enabled ? "Disable" : "Enable"}
                accessibilityLabel={`${service.enabled ? "Disable" : "Enable"} ${service.name}`}
                disabled={busy}
                busy={busy && writing === "toggle" + service.id && "Saving…"}
                onPress={() => void send(toggleService(service), "toggle" + service.id)}
              />
            </>
          )}
        </View>
      ),
    }));
  }

  const editing = managing && (draft.id ? canUpdate : canAdd);

  return (
    <>
      {canManage && (
        <Action
          title={managing ? "Done managing" : "Manage services"}
          secondary
          onPress={() => {
            setManaging(!managing);
            setDraft(blankService);
            setProblem("");
            setSaved("");
          }}
        />
      )}
      {!!problem && <Label kind="alert">{problem}</Label>}
      {!!saved && <Label kind="status">{saved}</Label>}
      {editing && (
        <Card>
          <Label kind="heading">{draft.id ? "Edit service" : "Add a service"}</Label>
          {!draft.id && (
            <>
              <Label>Start from</Label>
              <View style={row}>
                {servicePresets.map((preset) => (
                  <Action
                    key={preset.name}
                    title={preset.name}
                    accessibilityLabel={"Start from " + preset.name}
                    selected={draft.name === preset.name}
                    onPress={() => setDraft({ ...preset, url: draft.url })}
                  />
                ))}
              </View>
            </>
          )}
          <Field label="Name" value={draft.name} maxLength={60} onChangeText={(name) => setDraft({ ...draft, name })} />
          <Field
            label="What it is for"
            value={draft.subtitle}
            maxLength={120}
            onChangeText={(subtitle) => setDraft({ ...draft, subtitle })}
          />
          <Field
            label="Address"
            value={draft.url}
            maxLength={500}
            placeholder="https://"
            keyboardType="url"
            autoCapitalize="none"
            autoCorrect={false}
            onChangeText={(url) => setDraft({ ...draft, url })}
          />
          <Label>Icon</Label>
          <View style={row}>
            {serviceIcons.map((icon) => (
              <Action
                key={icon}
                title={icon}
                accessibilityLabel={"Icon " + icon}
                selected={draft.icon === icon}
                onPress={() => setDraft({ ...draft, icon })}
              />
            ))}
          </View>
          <Action title={draft.id ? "Save changes" : "Add service"} primary disabled={busy} busy={busy && writing === "save" && "Saving…"} onPress={() => void save()} />
          {!!draft.id && <Action title="Cancel" onPress={() => setDraft(blankService)} />}
        </Card>
      )}
      <Results
        gateway={gateway}
        tool="list_connected_services"
        title={managing ? "All services" : "Your services"}
        refreshToken={refresh}
        onSettled={settled}
        emptyMessage={
          managing
            ? "No services yet. Add the apps your household uses."
            : canAdd
              ? "No services to open. Choose Manage services to add or enable one."
              : "No services to open. Ask someone with write access to add one."
        }
        project={(data) => (managing ? manager : launcher)(connectedServices(data))}
      />
    </>
  );
}
