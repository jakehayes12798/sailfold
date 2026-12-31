import React, { useEffect, useState } from "react";
import { Alert, AppState, TextInput, View } from "react-native";
import Svg, { Path } from "react-native-svg";
import { locationLand } from "@sailfold/shared/locationLand";
import {
  grantLocation, loadLocation, locationGrant, locationMap, locationMode, locationRead,
  locationRevoke, locationStatus, locationUpdateMs, modeLabels, purposeLabels,
  revokeLocation, savePlace, savePlaceTool, setLocationMode, type HouseholdLocation, type LocationPurpose, type SharingMode,
} from "@sailfold/shared/location";
import { message, object } from "./gateway";
import type { Gateway } from "./gateway";
import {
  checkLocationPermission, locationCollectorAvailable, phoneLocationMode,
  startLocationCollection, stopLocationCollection,
} from "./locationCollector";
import { Action, Card, Label, usePalette } from "./ui";
import { useScreenSession } from "./workspaceState";

export function HouseholdLocationScreen({ gateway }: { gateway: Gateway }) {
  const { ready, revision } = useScreenSession();
  const palette = usePalette();
  const [data, setData] = useState<HouseholdLocation>();
  const [error, setError] = useState<string>();
  const [editError, setEditError] = useState<string>();
  const [phoneMode, setPhoneMode] = useState<SharingMode | null>(null);
  const [member, setMember] = useState("");
  const [purpose, setPurpose] = useState<LocationPurpose>("map");
  const [place, setPlace] = useState("");
  const [showPlaceForm, setShowPlaceForm] = useState(false);
  const [placeName, setPlaceName] = useState("");
  const [latitude, setLatitude] = useState("");
  const [longitude, setLongitude] = useState("");
  const [busy, setBusy] = useState(false);
  const [overview, setOverview] = useState(false);
  const [refresh, setRefresh] = useState(0);
  const enabled = gateway.has(locationRead);

  useEffect(() => {
    if (!ready || !enabled) {
      setData(undefined);
      return;
    }
    let serial = 0;
    const load = () => {
      const request = ++serial;
      if (AppState.currentState !== "active") {
        setData(undefined);
        return;
      }
      void Promise.all([loadLocation(gateway), phoneLocationMode()]).then(([next, local]) => {
        if (request !== serial) return;
        setPhoneMode(local);
        setData(next);
        setError(undefined);
      }, (cause) => {
        if (request !== serial) return;
        setData(undefined);
        setError(message(cause));
      });
    };
    load();
    const timer = setInterval(load, locationUpdateMs);
    const changes = AppState.addEventListener("change", load);
    return () => {
      serial++;
      clearInterval(timer);
      changes.remove();
    };
  }, [enabled, gateway, ready, refresh, revision]);

  async function change(action: () => Promise<unknown>) {
    setBusy(true);
    setEditError(undefined);
    try {
      await action();
    } catch (cause) {
      setEditError(message(cause));
    } finally {
      setRefresh((value) => value + 1);
      setBusy(false);
    }
  }

  if (!enabled) return <Label>Household Location is unavailable. Ask the home server operator to check this account’s access and Gateway version.</Label>;
  if (error) return <Card><Label>{error}</Label><Action title="Retry" onPress={() => setRefresh((value) => value + 1)} /></Card>;
  if (!data) return <Label>Loading Household Location…</Label>;

  const { pins, viewBox, landTransforms } = locationMap(data, overview);
  const { sharing, collectionPolicy } = data;
  const canSetMode = gateway.has(locationMode);
  const ownedPlaces = data.places.filter((item) => item.owned);
  const selectedMember = data.shareWith.find((person) => person.id === member);
  const selectedPlace = ownedPlaces.find((item) => item.id === place);
  const field = { minHeight: 48, borderWidth: 1, borderColor: palette.line, borderRadius: 8, color: palette.ink, paddingHorizontal: 10 };

  function collect(mode: "while-using" | "background") {
    const background = mode === "background";
    const explanation = background
      ? "Share when the app is in the background for up to 45 minutes, with a persistent Android notification. Location can use extra battery. Android, permission changes or lost connectivity can interrupt updates."
      : "Share while Sailfold is open and unlocked. Android asks for location permission. You can pause or turn off sharing at any time.";
    Alert.alert(modeLabels[mode], explanation, [
      { text: "Cancel", style: "cancel" },
      { text: "Enable on this phone", onPress: () => void change(async () => {
        if (!await checkLocationPermission(background))
          throw new Error("Android location permission was denied. Allow location in Settings, then enable sharing again.");
        const configured = object(await setLocationMode(gateway, mode, sharing.revision));
        if (typeof configured.revision !== "string")
          throw new Error("The home server did not return a location consent revision. Refresh sharing before trying again.");
        if (gateway.closed || AppState.currentState !== "active")
          throw new Error("Sailfold is no longer active. Reopen Household Location and start this phone again.");
        await startLocationCollection(gateway, mode, configured.revision,
          collectionPolicy.intervalSeconds, collectionPolicy.distanceMeters);
      }) },
    ]);
  }

  return (
    <>
      <Card>
        <Label kind="title">Household map</Label>
        {pins.length ? (
          <>
            <View accessibilityElementsHidden importantForAccessibility="no-hide-descendants" style={{
              minHeight: 212, borderWidth: 1, borderColor: palette.line, borderRadius: 16,
              backgroundColor: palette.canvas, position: "relative",
            }}>
              <Svg style={{ position: "absolute", left: 0, top: 0 }} width="100%" height="100%"
                viewBox={viewBox} preserveAspectRatio="none">
                {landTransforms.map((transform) => <Path key={transform} transform={transform} d={locationLand}
                  fillRule="evenodd" fill={palette.accent} opacity={0.13} />)}
              </Svg>
              {[25, 50, 75].map((line) => <React.Fragment key={line}>
                <View style={{ position: "absolute", top: `${line}%`, width: "100%", height: 1, backgroundColor: palette.line }} />
                <View style={{ position: "absolute", left: `${line}%`, height: "100%", width: 1, backgroundColor: palette.line }} />
              </React.Fragment>)}
              <View style={{ position: "absolute", right: 8, top: 6 }}><Label>↑ N</Label></View>
              {pins.map((pin) => <View key={pin.id} style={{
                position: "absolute", top: `${pin.top}%`, left: `${pin.left}%`,
                transform: [{ translateX: -15 }, { translateY: -15 }], alignItems: "center",
                justifyContent: "center", width: 30, height: 30, borderRadius: pin.kind === "place" ? 5 : 15,
                borderWidth: 2, borderStyle: pin.kind === "stale" ? "dashed" : "solid",
                borderColor: palette.accent, backgroundColor: palette.surface,
              }}><Label>{pin.number}</Label></View>)}
            </View>
            <Action title={overview ? "Fit map to pins" : "Show wider area"} onPress={() => setOverview(!overview)} />
            {pins.map((pin) => <Label key={pin.id}>
              {pin.number}. {pin.name} · {pin.kind === "place" ? "Saved place" : pin.kind === "recent" ? "Recent" : "Stale"}
            </Label>)}
          </>
        ) : <Label>No authorized positions or saved places are available to show.</Label>}
        {data.members.map((reading) => <View key={reading.personId}>
          <Label kind="title">{reading.name}</Label>
          <Label>{locationStatus(reading)}</Label>
        </View>)}
        <Action title="Refresh location" disabled={busy} onPress={() => setRefresh((value) => value + 1)} />
      </Card>
      {gateway.has(savePlaceTool) && <Card>
        <Action title="Save a place" expanded={showPlaceForm} onPress={() => setShowPlaceForm(!showPlaceForm)} />
        {showPlaceForm && <>
          <Label>Name</Label>
          <TextInput accessibilityLabel="Name" value={placeName} onChangeText={setPlaceName} style={field} />
          <Label>Latitude</Label>
          <TextInput accessibilityLabel="Latitude" value={latitude} onChangeText={setLatitude} style={field} autoCorrect={false} />
          <Label>Longitude</Label>
          <TextInput accessibilityLabel="Longitude" value={longitude} onChangeText={setLongitude} style={field} autoCorrect={false} />
          <Action title="Save personal place" disabled={busy} onPress={() => void change(async () => {
            await savePlace(gateway, placeName, latitude, longitude);
            setPlaceName("");
            setLatitude("");
            setLongitude("");
            setShowPlaceForm(false);
          })} />
        </>}
      </Card>}
      {editError && <Label kind="alert">{editError}</Label>}
      <Card>
        <Label kind="title">Your sharing</Label>
        <Label>Mode · {modeLabels[sharing.mode]}</Label>
        <Label>{phoneMode ? "This phone · " + modeLabels[phoneMode] : "This phone is idle."}</Label>
        {canSetMode && locationCollectorAvailable && <>
          <Action title="Enable while using" disabled={busy || phoneMode === "while-using"} onPress={() => collect("while-using")} />
          <Action title="Enable background sharing" disabled={busy || phoneMode === "background"} onPress={() => collect("background")} />
        </>}
        {!locationCollectorAvailable && <Label>Start collection in the Sailfold Android app.</Label>}
        {canSetMode && sharing.mode !== "off" && <>
          {sharing.mode !== "paused" && <Action title="Pause sharing" disabled={busy} onPress={() => void change(async () => {
            await stopLocationCollection();
            await setLocationMode(gateway, "paused", sharing.revision);
          })} />}
          <Action title="Turn off sharing" disabled={busy} onPress={() => Alert.alert(
            "Turn off sharing?", "This deletes your last observation and revokes all your location grants.",
            [{ text: "Cancel", style: "cancel" }, { text: "Turn off", style: "destructive",
              onPress: () => void change(async () => {
                await stopLocationCollection();
                await setLocationMode(gateway, "off", sharing.revision);
              }) }],
          )} />
        </>}
      </Card>
      <Card>
        <Label kind="title">People and purposes with access</Label>
        {!data.grants.length && <Label>No active location grants.</Label>}
        {data.grants.map((grant) => <View key={grant.id}>
          <Label>{grant.member} · {purposeLabels[grant.purpose]}{grant.place && (" · " + grant.place)}</Label>
          {gateway.has(locationRevoke) && <Action title={"Revoke access for " + grant.member} disabled={busy}
            onPress={() => Alert.alert("Revoke location access?", purposeLabels[grant.purpose] + " · " + grant.member,
              [{ text: "Cancel", style: "cancel" }, { text: "Revoke", style: "destructive",
                onPress: () => void change(() => revokeLocation(gateway, grant.id)) }])} />}
        </View>)}
        {gateway.has(locationGrant) && sharing.mode !== "off" && data.shareWith.length > 0 && <>
          <Label kind="title">Grant access</Label>
          {data.shareWith.map((person) => <Action key={person.id} title={person.name}
            primary={person.id === member} disabled={busy} onPress={() => setMember(person.id)} />)}
          {!!selectedMember && Object.entries(purposeLabels).map(([key, label]) => <Action key={key}
            title={label} primary={purpose === key} disabled={busy} onPress={() => setPurpose(key as LocationPurpose)} />)}
          {!!selectedMember && purpose !== "map" && (ownedPlaces.length ? ownedPlaces.map((item) => <Action key={item.id}
            title={item.name} primary={place === item.id} disabled={busy} onPress={() => setPlace(item.id)} />)
            : <Label>Save a place you own before granting feature proximity access.</Label>)}
          <Action title="Continue to confirmation" disabled={busy || !selectedMember || (purpose !== "map" && !selectedPlace)}
            onPress={() => {
              if (!selectedMember) return;
              Alert.alert("Grant location access?", selectedMember.name + " · " + purposeLabels[purpose] +
                (purpose !== "map" && selectedPlace ? " · " + selectedPlace.name : ""),
                [{ text: "Cancel", style: "cancel" }, { text: "Grant access",
                  onPress: () => void change(() => grantLocation(gateway, selectedMember.id, purpose, selectedPlace?.id)) }]);
            }} />
        </>}
      </Card>
    </>
  );
}
