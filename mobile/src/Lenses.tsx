import React, { useState } from "react";
import { Capture } from "./Capture";
import { Handoff } from "./Handoff";
import { available } from "@sailfold/shared/lensViews";
import { accountsSummary, inWords } from "@sailfold/shared/memberViews";
import { RecordPhotos, type PhotoTarget } from "./RecordPhotos";
import { Health } from "./Health";
import { PetPage, Pets } from "./Pets";
import { Sail } from "./Sail";
import { petIdFromRoute, petRoute } from "./navigation";
import { Results } from "./Results";
import { View } from "react-native";
import { Heart, PawPrint, Wallet } from "./icons";
import { Action, Card, Label, usePalette } from "./ui";
import type { Screen } from "./Workspace";

const lensIcons: Record<string, typeof Heart> = { Health: Heart, Finance: Wallet, Pets: PawPrint };

function LensIcon({ lens }: { lens: string }) {
  const c = usePalette();
  const Icon = lensIcons[lens] ?? Heart;
  return (
    <View style={{ width: 36, height: 36, borderRadius: 18, alignItems: "center", justifyContent: "center", backgroundColor: c.accentSoft }}>
      <Icon size={18} strokeWidth={1.7} color={c.accent} />
    </View>
  );
}

export function Lenses({ gateway, detail, open }: Screen) {
  const selectedPet = petIdFromRoute(detail);
  // Held here, above the record rows, which unmount while they reload after the photo picker closes.
  const [photos, setPhotos] = useState<PhotoTarget>();
  const [accounts, setAccounts] = useState<unknown>();
  const withPhotos = <Row extends { title: string; photos?: { kind: string; recordId: string } }>(row: Row) => {
    const target = row.photos;
    if (!target || !gateway.has("list_attachments")) return row;
    return {
      ...row,
      action: (
        <Action
          title="Photos and videos"
          accessibilityLabel={"Photos and videos for " + row.title}
          onPress={() => setPhotos({ ...target, title: row.title })}
        />
      ),
    };
  };
  const panel = !!photos && (
    <RecordPhotos key={photos.recordId} gateway={gateway} target={photos} close={() => setPhotos(undefined)} />
  );
  const openPet = (id: string) => {
    const route = petRoute(id);
    if (route) open("Lenses", route);
  };
  if (selectedPet)
    return gateway.has("get_pet_record") ? (
      <>
        <PetPage key={selectedPet} gateway={gateway} petId={selectedPet} open={openPet} />
        <Action title="Ask about this pet" onPress={() => open("Ask", detail)} />
      </>
    ) : (
      <Label>
        This pet record is unavailable with your current access. Return to
        Household pets or check your access with your home server operator.
      </Label>
    );

  const options = available(gateway);
  if (!options.length)
    return (
      <Label>
        No Lenses are available with your current access. Ask your home server
        operator to check your account.
      </Label>
    );
  if (!detail)
    return (
      <>
        <Sail title="Lenses" context="What Sailfold keeps for you" />
        <Capture gateway={gateway} />
        {[...new Set(options.map((view) => view.lens))].map((lens) => (
          <Card key={lens}>
            <LensIcon lens={lens} />
            <Action
              title={"Open " + lens}
              secondary
              accessibilityLabel={
                "Open " +
                lens +
                ". " +
                options
                  .filter((view) => view.lens === lens)
                  .map((view) => view.title)
                  .join(". ")
              }
              onPress={() => open("Lenses", lens)}
            />
            <Label>
              {options
                .filter((view) => view.lens === lens)
                .map((view) => view.title)
                .join(" • ")}
            </Label>
          </Card>
        ))}
      </>
    );

  const sections = options.filter((view) => view.lens === detail);
  const ask = !!sections.length && <Action title={"Ask about " + detail} onPress={() => open("Ask", detail)} />;
  if (detail === "Pets" && sections.some((view) => view.tool === "list_pets"))
    return (
      <>
        <Pets gateway={gateway} open={openPet} />
        {ask}
      </>
    );
  if (detail === "Health" && sections.length)
    return (
      <Health gateway={gateway} views={sections} decorate={withPhotos}>
        {panel}
        {ask}
      </Health>
    );
  let summary: string | undefined;
  try {
    if (accounts !== undefined) summary = accountsSummary(accounts);
  } catch {
    summary = undefined; // The accounts list says what is wrong with the same answer.
  }
  return (
    <>
      <Sail title={detail} context={detail === "Finance" ? "Your accounts" : undefined} heading={summary} />
      {!sections.length && (
        <Label>
          This Lens is unavailable with your current access. Return to Lenses to
          see what you can open.
        </Label>
      )}
      {sections.map((view) => {
        const shown = inWords(view);
        return (
          <Results
            key={view.tool}
            gateway={gateway}
            {...shown}
            {...(view.tool === "list_finance_accounts" && { onData: setAccounts })}
            project={(data) => shown.project(data).map(withPhotos)}
            filterable
            limit={5}
          />
        );
      })}
      {panel}
      {ask}
      {detail === "Finance" && gateway.has("start_credit_report_import") && (
        <Card>
          <Label kind="heading">Credit report</Label>
          <Label>
            Choose a text-based credit report PDF in the browser. Review the
            extracted text before saving. You can leave without saving. The
            upload link expires after 15 minutes.
          </Label>
          <Handoff
            gateway={gateway}
            kind="report"
            title="Import a credit report"
          />
        </Card>
      )}
    </>
  );
}
