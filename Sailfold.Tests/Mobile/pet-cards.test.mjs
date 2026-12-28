import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mobileModule, mount, screen } from "./screen.mjs";
import * as gatewayModule from "../../mobile/src/gateway.ts";

const pets = [
  { id: "11111111-1111-4111-8111-111111111111", name: "Pixel", Species: "Cat", Breed: "Domestic Shorthair", Status: "Active" },
  { id: "22222222-2222-4222-8222-222222222222", name: "Biscuit", Species: "Dog", Breed: "Beagle", Status: "Active" },
];
const native = { View: "View", Text: "Text", Pressable: "Pressable", Image: "Image" };
const ui = { Action: "Action", Label: "Label", Card: "Card", Field: "Field", usePalette: () => ({}) };

const photos = mobileModule("photos.ts", { "./gateway": gatewayModule });
const { loadProfilePhoto } = mobileModule("ProfilePhoto.tsx", {
  "./gateway": gatewayModule,
  "./photos": photos,
  "./photoPicker": { photoPicker: null },
  "./workspaceState": {},
});

async function petList(tools, opened, server = {}) {
  const Lenses = screen("Lenses", {
    "./Handoff": { Handoff: "Handoff" },
    "./ProfilePhoto": { ProfilePhoto: "ProfilePhoto", loadProfilePhoto },
  });
  const gateway = { has: (tool) => tools.includes(tool), call: async () => pets, ...server };
  const lenses = await mount(Lenses, { gateway, detail: "Pets", open: (...to) => opened.push(to) });
  const query = lenses.find("Results").find((found) => found.tool === "list_pets");
  await lenses.close();

  const { PictureCard } = mobileModule("PictureCard.tsx", { "react-native": native, "./ui": ui });
  const Results = screen("Results", {
    "react-native": native,
    "./ui": ui,
    "./PictureCard": { PictureCard },
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 0 }) },
  });
  return mount(Results, { ...query, gateway });
}

test("each openable pet card is one button that opens that pet", async () => {
  const opened = [];
  const view = await petList(["list_pets", "get_pet_record"], opened);
  try {
    const cards = view.find("Pressable");
    assert.deepEqual(
      cards.map((card) => [card.accessibilityRole, card.accessibilityLabel]),
      [
        ["button", "Pixel. Cat · Domestic Shorthair · Active. No profile photo"],
        ["button", "Biscuit. Dog · Beagle · Active. No profile photo"],
      ],
    );
    assert.ok(!view.find("Action").some((action) => action.title.startsWith("Open ")));
    for (const card of cards) await act(() => card.onPress());
    assert.deepEqual(opened, pets.map((pet) => ["Lenses", "pet/" + pet.id]));
    assert.equal(view.find("Text").length, 2);
    assert.equal(view.find("Text")[0].children.replaceAll("\n", " "), "No profile photo");
  } finally {
    await view.close();
  }
});

test("without pet record access a card shows its details and is not a button", async () => {
  const view = await petList(["list_pets"], []);
  try {
    assert.equal(view.find("Pressable").length, 0);
    const card = view.find("View").find((found) => found.accessibilityLabel?.startsWith("Pixel."));
    assert.equal(card.accessible, true);
    assert.equal(card.accessibilityRole, undefined);
    assert.ok(view.find("Label").some((label) => label.children === "Pixel"));
  } finally {
    await view.close();
  }
});

const photoOf = (pet) => ({ id: pet.id.replace(/^./, "9"), fileName: "fixture.jpg", kind: "profile" });
const listPhotos = (withPhoto) => async (name, args) =>
  name === "list_pets" ? pets : withPhoto.filter((pet) => pet.id === args.subjectId).map(photoOf);
const jpeg = async () => ({ type: "image/jpeg", bytes: new Uint8Array([255, 216, 255]) });
const cardLabels = (view) => view.find("Pressable").map((card) => card.accessibilityLabel);

test("filtering the list never gives a pet another pet's photo", async () => {
  const [pixel, biscuit] = pets;
  const view = await petList(["list_pets", "get_pet_record", "list_attachments"], [], {
    call: listPhotos([pixel]),
    photoContent: jpeg,
  });
  const filter = (text) => act(() => view.find("Field")[0].onChangeText(text));
  try {
    await filter("Biscuit");
    assert.equal(view.find("Image").length, 0);
    assert.deepEqual(cardLabels(view), ["Biscuit. Dog · Beagle · Active. No profile photo"]);
    await filter("");
    assert.equal(view.find("Image").length, 1);
    assert.deepEqual(cardLabels(view), [
      "Pixel. Cat · Domestic Shorthair · Active. Has a profile photo",
      "Biscuit. Dog · Beagle · Active. No profile photo",
    ]);
  } finally {
    await view.close();
  }
});

for (const [outcome, reason] of [
  ["refused", new gatewayModule.GatewayError("Synthetic refusal.")],
  ["failed", new TypeError("Synthetic network failure.")],
])
  for (const step of ["list_attachments", "photoContent"])
    test("a photo fetch " + outcome + " at " + step + " leaves that pet's placeholder", async () => {
      const [pixel] = pets;
      const asked = [];
      const list = listPhotos(pets);
      const view = await petList(["list_pets", "get_pet_record", "list_attachments"], [], {
        async call(name, args) {
          if (step === name && args.subjectId === pixel.id) {
            asked.push(name);
            throw reason;
          }
          return list(name, args);
        },
        async photoContent(id) {
          if (step === "photoContent" && id === photoOf(pixel).id) {
            asked.push(step);
            throw reason;
          }
          return jpeg();
        },
      });
      try {
        assert.deepEqual(asked, [step]);
        assert.equal(view.find("Image").length, 1);
        assert.deepEqual(cardLabels(view), [
          "Pixel. Cat · Domestic Shorthair · Active. No profile photo",
          "Biscuit. Dog · Beagle · Active. Has a profile photo",
        ]);
      } finally {
        await view.close();
      }
    });
