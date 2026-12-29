import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mobileModule, mount, screen } from "./screen.mjs";
import * as gatewayModule from "../../mobile/src/gateway.ts";

const pets = [
  { id: "11111111-1111-4111-8111-111111111111", name: "Pixel", species: "Cat", breed: "Domestic Shorthair", status: "Active" },
  { id: "22222222-2222-4222-8222-222222222222", name: "Biscuit", species: "Dog", breed: "Beagle", status: "Active" },
];
const native = { View: "View", Text: "Text", Pressable: "Pressable", Image: "Image" };
const ui = { Action: "Action", Label: "Label", Card: "Card", Field: "Field", DecisionModal: "DecisionModal", usePalette: () => ({}) };

const photos = mobileModule("photos.ts", { "./gateway": gatewayModule });
const { loadProfilePhoto } = mobileModule("ProfilePhoto.tsx", {
  "./gateway": gatewayModule,
  "./photos": photos,
  "./photoPicker": { photoPicker: null },
  "./workspaceState": {},
});

const session = { useScreenSession: () => ({ ready: true, revision: 0 }) };

let careWritten = 0;

async function petList(tools, opened, server = {}) {
  const { PictureCard } = mobileModule("PictureCard.tsx", {
    "react-native": native,
    "./ui": ui,
    "./workspaceState": session,
  });
  const { useAnswer } = mobileModule("useAnswer.ts", { "./workspaceState": session });
  const Pets = screen("Pets", {
    "react-native": native,
    "./ui": ui,
    "./ProfilePhoto": { ProfilePhoto: "ProfilePhoto", loadProfilePhoto },
    "./PictureCard": { PictureCard },
    "./useAnswer": { useAnswer },
    "./workspaceState": session,
    "./gateway": gatewayModule,
    "./careWrites": { careChanged: () => careWritten++ },
  });
  const gateway = { has: (tool) => tools.includes(tool), call: async () => pets, ...server };
  return mount(Pets, { gateway, open: (id) => opened.push(["Lenses", "pet/" + id]) });
}

const names = [
  "Pixel. Cat · Domestic Shorthair. No profile photo",
  "Biscuit. Dog · Beagle. No profile photo",
];
test("each openable pet card is one button that opens that pet", async () => {
  const opened = [];
  const view = await petList(["list_pets", "get_pet_record"], opened);
  try {
    const cards = view.find("Pressable");
    assert.deepEqual(
      cards.map((card) => [card.accessibilityRole, card.accessibilityLabel]),
      [...names].reverse().map((label) => ["button", label]),
    );
    assert.ok(!view.find("Action").some((action) => action.title.startsWith("Open ")));
    for (const card of cards) await act(() => card.onPress());
    assert.deepEqual(opened, [...pets].reverse().map((pet) => ["Lenses", "pet/" + pet.id]));
    
    assert.ok(view.find("Text").some((text) => String(text.children).replaceAll("\n", " ") === "No profile photo"));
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
  // The name filter appears past a dozen pets.
  const many = [...pets, ...Array.from({ length: 11 }, (_, n) => ({ id: `33333333-3333-4333-8333-${String(n).padStart(12, "0")}`, name: "Zed " + n }))];
  const view = await petList(["list_pets", "get_pet_record", "list_attachments"], [], {
    call: async (name, args) => (name === "list_pets" ? many : listPhotos([pixel])(name, args)),
    photoContent: jpeg,
  });
  const filter = (text) => act(() => view.find("Field")[0].onChangeText(text));
  try {
    await filter("Biscuit");
    assert.equal(view.find("Image").length, 0);
    assert.deepEqual(cardLabels(view), ["Biscuit. Dog · Beagle. No profile photo"]);
    await filter("");
    assert.equal(view.find("Image").length, 1);
    assert.deepEqual(cardLabels(view).slice(0, 2), [
      "Biscuit. Dog · Beagle. No profile photo",
      "Pixel. Cat · Domestic Shorthair. Has a profile photo",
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
          "Biscuit. Dog · Beagle. Has a profile photo",
          "Pixel. Cat · Domestic Shorthair. No profile photo",
        ]);
      } finally {
        await view.close();
      }
    });

const day = (offset) => {
  const date = new Date();
  date.setDate(date.getDate() + offset);
  return [date.getFullYear(), date.getMonth() + 1, date.getDate()].map((part) => String(part).padStart(2, "0")).join("-");
};

test("the most urgent pet is first, its care is in words, and Mark done asks before writing", async () => {
  const [pixel, biscuit] = pets;
  let reminders = [
    { id: "r1", petId: pixel.id, item: "Synthetic booster", dueOn: day(-2), status: "overdue" },
    { id: "r2", petId: biscuit.id, item: "Synthetic refill", dueOn: day(4), status: "upcoming" },
  ];
  const written = [];
  const view = await petList(["list_pets", "get_pet_record", "get_upcoming_due", "complete_pet_care_reminder"], [], {
    call: async (name, args) => {
      if (name === "list_pets") return pets;
      if (name === "get_upcoming_due") return reminders;
      written.push([name, args.id]);
      reminders = reminders.slice(1);
      return {};
    },
  });
  try {
    const [first, second] = cardLabels(view);
    assert.match(first, /^Pixel\..*Overdue by 2 days: Synthetic booster/);
    assert.match(second, /^Biscuit\..*Due .*: Synthetic refill/);
    const [sail] = view.find("Sail");
    assert.equal(sail.heading, "1 needs you");
    const [mark] = sail.needs;
    const button = await mount(() => mark.action, {});
    await button.press("Mark done");
    assert.equal(written.length, 0, "nothing is written before the confirmation");
    const before = careWritten;
    await button.press("Confirm");
    assert.deepEqual(written, [["complete_pet_care_reminder", "r1"]]);
    assert.equal(careWritten, before + 1, "lists kept on other screens are told");
    await button.close();
  } finally {
    await view.close();
  }
});

test("pictures line up whether or not a care card has a corner marker", async () => {
  const { PictureCard } = mobileModule("PictureCard.tsx", {
    "react-native": native,
    "./ui": ui,
    "./workspaceState": session,
    "./icons": { Calendar: "Calendar", CircleAlert: "CircleAlert", Clock: "Clock" },
  });
  const rightPadding = async (level) => {
    const view = await mount(PictureCard, { title: "Pixel", detail: "Cat", placeholder: "No profile photo", level });
    const card = view.find("View").find((found) => found.accessibilityLabel?.startsWith("Pixel."));
    await view.close();
    return card.style.paddingRight;
  };
  const padding = [];
  for (const level of ["overdue", "today", "soon", "none"]) padding.push(await rightPadding(level));
  assert.equal(new Set(padding).size, 1, "every care card keeps the same room: " + padding);
  // A picture card that never carries a marker keeps its ordinary padding.
  assert.ok((await rightPadding(undefined)) < padding[0]);
});

test("reminders that cannot be read claim nothing about care, and their retry asks for them again", async () => {
  let reply = {};
  const view = await petList(["list_pets", "get_upcoming_due"], [], {
    call: async (name) => (name === "list_pets" ? pets : reply),
  });
  try {
    assert.equal(view.find("Sail")[0].heading, undefined);
    assert.ok(!view.find("View").some((found) => found.accessibilityLabel?.includes("Nothing due")));
    const said = view.find("Label").filter((label) => label.kind === "alert").map((label) => [label.children].flat().join(""));
    assert.equal(said.length, 1);
    assert.match(said[0], /^Care reminders did not load\./);
    reply = [];
    await view.press("Try loading reminders again");
    assert.equal(view.find("Sail")[0].heading, "Nothing needs you today");
  } finally {
    await view.close();
  }
});

const alerts = (view) => view.find("Label").filter((label) => label.kind === "alert").map((label) => [label.children].flat().join(""));
const statuses = (view) => view.find("Label").filter((label) => label.kind === "status").map((label) => [label.children].flat().join(""));

test("care due today is marked on the card and counted in the header", async () => {
  const [pixel] = pets;
  const view = await petList(["list_pets", "get_pet_record", "get_upcoming_due"], [], {
    call: async (name) =>
      name === "list_pets" ? pets : [{ id: "r1", petId: pixel.id, item: "Synthetic dose", dueOn: day(0), status: "upcoming" }],
  });
  try {
    assert.match(cardLabels(view)[0], /^Pixel\..*Due today: Synthetic dose/);
    const [sail] = view.find("Sail");
    assert.equal(sail.heading, "1 needs you");
    assert.deepEqual(sail.needs.map((need) => [need.item, need.who, need.daysOverdue === 0]), [["Synthetic dose", "Pixel", true]]);
  } finally {
    await view.close();
  }
});

test("the list says it is loading pets and reminders until each answers", async () => {
  const answers = {};
  const view = await petList(["list_pets", "get_upcoming_due"], [], {
    call: (name) => new Promise((resolve) => (answers[name] = resolve)),
  });
  try {
    assert.deepEqual(statuses(view), ["Loading care reminders…", "Loading household pets…"]);
    assert.equal(view.find("Sail")[0].heading, undefined);
    assert.ok(!view.find("Label").some((label) => String(label.children).startsWith("No pets yet")));
    await act(async () => answers.list_pets(pets));
    assert.deepEqual(statuses(view), ["Loading care reminders…"]);
    await act(async () => answers.get_upcoming_due([]));
    assert.deepEqual(statuses(view), []);
  } finally {
    await view.close();
  }
});

test("a failed pet request says why, claims no empty household, and its retry loads the pets", async () => {
  let fail = true;
  const view = await petList(["list_pets", "get_pet_record"], [], {
    call: async () => {
      if (fail) throw new gatewayModule.GatewayError("Synthetic refusal.");
      return pets;
    },
  });
  try {
    assert.deepEqual(alerts(view), ["Household pets did not load. Synthetic refusal."]);
    assert.deepEqual(statuses(view), []);
    assert.ok(!view.find("Label").some((label) => String(label.children).startsWith("No pets yet")));
    assert.equal(view.find("Pressable").length, 0);
    fail = false;
    await view.press("Try loading pets again");
    assert.deepEqual(alerts(view), []);
    assert.equal(view.find("Pressable").length, 2);
  } finally {
    await view.close();
  }
});
