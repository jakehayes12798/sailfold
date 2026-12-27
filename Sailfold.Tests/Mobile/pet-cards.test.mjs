import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mobileModule, mount, screen } from "./screen.mjs";

const pets = [
  { id: "11111111-1111-4111-8111-111111111111", name: "Pixel", Species: "Cat", Breed: "Domestic Shorthair", Status: "Active" },
  { id: "22222222-2222-4222-8222-222222222222", name: "Biscuit", Species: "Dog", Breed: "Beagle", Status: "Active" },
];
const native = { View: "View", Text: "Text", Pressable: "Pressable" };
const ui = { Action: "Action", Label: "Label", Card: "Card", Field: "Field", usePalette: () => ({}) };

async function petList(tools, opened) {
  const Lenses = screen("Lenses", { "./Handoff": { Handoff: "Handoff" } });
  const gateway = { has: (tool) => tools.includes(tool), call: async () => pets };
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
