import React, { useState } from "react";
import { Capture } from "./Capture";
import { Handoff } from "./Handoff";
import { available } from "@sailfold/shared/lensViews";
import { petDetails } from "@sailfold/shared/petDetails";
import { RecordPhotos, type PhotoTarget } from "./RecordPhotos";
import { loadProfilePhoto, ProfilePhoto } from "./ProfilePhoto";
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
  if (selectedPet) {
    if (!gateway.has("get_pet_record"))
      return (
        <Label>
          This pet record is unavailable with your current access. Return to
          Household pets or check your access with your home server operator.
        </Label>
      );

    const details = petDetails(selectedPet);
    return (
      <>
        {gateway.has("list_attachments") && (
          <ProfilePhoto
            key={selectedPet}
            gateway={gateway}
            subjectId={selectedPet}
          />
        )}
        <Results
          gateway={gateway}
          {...details}
          project={(data) => details.project(data).map(withPhotos)}
        >
          {panel}
          <Action
            title="Ask about this pet"
            onPress={() => open("Ask", detail)}
          />
        </Results>
      </>
    );
  }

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
  return (
    <>
      {!sections.length && (
        <Label>
          This Lens is unavailable with your current access. Return to Lenses to
          see what you can open.
        </Label>
      )}
      {sections.map((view) => (
        <Results
          key={view.tool}
          gateway={gateway}
          {...view}
          project={(data) =>
            view.project(data).map((row) => {
              const route = gateway.has("get_pet_record") && petRoute(row.petId);
              const petId = row.petId;
              const pictured =
                petId && view.tool === "list_pets" && gateway.has("list_attachments")
                  ? {
                      ...row,
                      loadPicture: () =>
                        loadProfilePhoto(gateway, petId).then(
                          (found) => found?.uri,
                        ),
                    }
                  : row;
              return route
                ? {
                    ...pictured,
                    onPress: () => open("Lenses", route),
                  }
                : withPhotos(pictured);
            })
          }
          filterable
          limit={5}
        />
      ))}
      {panel}
      {!!sections.length && (
        <Action
          title={"Ask about " + detail}
          onPress={() => open("Ask", detail)}
        />
      )}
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
