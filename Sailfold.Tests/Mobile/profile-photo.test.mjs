import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mobileModule, mount, screen } from "./screen.mjs";
import * as gatewayModule from "../../mobile/src/gateway.ts";

const petId = "11111111-1111-4111-8111-111111111111";
const photoId = "33333333-3333-4333-8333-333333333333";
const picked = { uri: "content://picker/face.jpg", name: "face.jpg", type: "image/jpeg", size: 3 };
const photos = mobileModule("photos.ts", { "./gateway": gatewayModule });

// React Native's FormData takes this file shape as it is; Node's would turn it into a string.
class NativeFormData {
  parts = new Map();
  append(name, value) { this.parts.set(name, value); }
  get(name) { return this.parts.get(name); }
}

function server({ stored = [], failure } = {}) {
  const uploads = [];
  const gateway = {
    has: () => true,
    async call(name) {
      if (name === "remove_attachment") stored.length = 0;
      return stored.slice();
    },
    async uploadPhoto(body) {
      uploads.push(JSON.parse(body.get("metadata")));
      if (failure) throw new Error(failure);
      stored.splice(0, stored.length, { id: photoId, kind: "profile", fileName: "face.jpg" });
      return { attachment: { id: photoId }, alreadyAttached: false };
    },
    async photoContent() {
      return { type: "image/jpeg", bytes: new Uint8Array([255, 216, 255]) };
    },
  };
  return { gateway, uploads };
}

async function withProfile(world, pick, check) {
  const NodeFormData = globalThis.FormData;
  globalThis.FormData = NativeFormData;
  const ProfilePhoto = screen("ProfilePhoto", {
    "react-native": { Image: "Image", View: "View", Text: "Text" },
    "./gateway": gatewayModule,
    "./photos": photos,
    "./photoPicker": { photoPicker: { pick, read: async () => new Uint8Array([255, 216, 255]) } },
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 0 }) },
  });
  const view = await mount(ProfilePhoto, { gateway: world.gateway, subjectId: petId });
  try {
    await check(view);
  } finally {
    await view.close();
    globalThis.FormData = NodeFormData;
  }
}
const shown = (view) => view.find("Text").map((text) => text.children);

test("a picked photo is saved as the profile photo and can be removed", async () => {
  const world = server();
  await withProfile(world, async () => [picked], async (view) => {
    assert.deepEqual(shown(view), ["No profile photo"]);
    await view.press("Set profile photo");
    assert.equal(world.uploads.length, 0);
    await view.press("Save profile photo");
    assert.deepEqual(world.uploads, [{ kind: "profile", recordId: petId, caption: null }]);
    assert.equal(view.find("Image").length, 1);
    await view.press("Remove profile photo");
    await view.press("Confirm remove");
    assert.equal(view.find("Image").length, 0);
  });
});

test("a refused replacement keeps the previous photo and says why", async () => {
  const world = server({
    stored: [{ id: photoId, kind: "profile", fileName: "old.jpg" }],
    failure: "Synthetic refusal.",
  });
  await withProfile(world, async () => [picked], async (view) => {
    await view.press("Replace profile photo");
    await view.press("Save profile photo");
    assert.equal(view.find("Image").length, 1);
    assert.ok(view.find("Label").some((label) => label.children === "Synthetic refusal."));
  });
});

test("an oversized replacement is explained, never sent, and keeps the previous photo", async () => {
  const world = server({ stored: [{ id: photoId, kind: "profile", fileName: "old.jpg" }] });
  const huge = { ...picked, size: photos.maxPhotoBytes + 1 };
  await withProfile(world, async () => [huge], async (view) => {
    await view.press("Replace profile photo");
    await view.press("Save profile photo");
    assert.ok(view.find("Label").some((label) => label.children === "This photo exceeds the 50 MB upload limit. Choose a smaller copy."));
    assert.equal(world.uploads.length, 0);
    assert.equal(view.find("Image").length, 1);
  });
});

test("a pet's page shows the profile photo control only with access to its photos", async () => {
  const session = { useScreenSession: () => ({ ready: true, revision: 0 }) };
  const { useAnswer } = mobileModule("useAnswer.ts", { "./workspaceState": session });
  const PetPage = screen(
    "Pets",
    { "./Results": { Results: "Results" }, "./workspaceState": session, "./useAnswer": { useAnswer } },
    "PetPage",
  );
  for (const [tools, expected] of [
    [["get_pet_record", "list_attachments"], [petId]],
    [["get_pet_record"], []],
  ]) {
    const view = await mount(PetPage, { gateway: { has: (tool) => tools.includes(tool), call: async () => [] }, petId, open() {} });
    assert.deepEqual(view.find("ProfilePhoto").map((control) => control.subjectId), expected);
    await view.close();
  }
});

test("a profile asks the picker for photos only and will not save a video", async () => {
  const world = server();
  const asked = [];
  const pick = async (photosOnly) => {
    asked.push(photosOnly);
    return [{ uri: "content://picker/clip", name: "clip.mp4", type: "video/mp4", size: 3 }];
  };
  await withProfile(world, pick, async (view) => {
    await view.press("Set profile photo");
    assert.deepEqual(asked, [true]);
    assert.ok(view.find("Label").some((label) => label.children === "A profile takes a photo, not a video. Choose a photo."));
    assert.ok(!view.find("Action").some((action) => action.title === "Save profile photo"));
    assert.equal(world.uploads.length, 0);
  });
});

test("a pet list card shows the loaded photo and says so to a screen reader", async () => {
  const { PictureCard } = mobileModule("PictureCard.tsx", {
    "react-native": { Image: "Image", Pressable: "Pressable", Text: "Text", View: "View" },
  });
  const view = await mount(PictureCard, {
    title: "Pixel",
    detail: "Cat",
    placeholder: "No profile photo",
    load: async () => "data:image/jpeg;base64,/9j/",
    onPress() {},
  });
  await act(async () => {});
  assert.equal(view.find("Image").length, 1);
  assert.equal(view.find("Pressable")[0].accessibilityLabel, "Pixel. Cat. Has a profile photo");
  await view.close();
});

test("Android offers a photo for each visible person, and no changes on someone who only shared", async () => {
  const people = [
    { id: petId, name: "Sample Parent", relationship: "you", canManage: true },
    { id: photoId, name: "Sample Relative", relationship: "shared with you", canManage: false },
  ];
  const client = await import("../../packages/shared/src/client.ts");
  const shared = mobileModule("../../packages/shared/src/people.ts", {
    "./lensViews.ts": await import("../../packages/shared/src/lensViews.ts"),
    "./client.ts": client,
  });
  const PeoplePhotos = screen("PeoplePhotos", {
    "./gateway": gatewayModule,
    "@sailfold/shared/people": shared,
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 0 }) },
  });
  const view = await mount(PeoplePhotos, { gateway: { has: () => true, call: async () => ({ people }) } });
  assert.deepEqual(
    view.find("ProfilePhoto").map(({ subjectId, canManage }) => [subjectId, canManage]),
    [[petId, true], [photoId, false]],
  );
  await view.press("Refresh");
  assert.deepEqual(view.find("ProfilePhoto").map(({ refreshToken }) => refreshToken), [1, 1]);
  await view.close();

  const world = server({ stored: [{ id: photoId, kind: "profile", fileName: "old.jpg" }] });
  const ProfilePhoto = screen("ProfilePhoto", {
    "react-native": { Image: "Image", View: "View", Text: "Text" },
    "./gateway": gatewayModule,
    "./photos": photos,
    "./photoPicker": { photoPicker: { pick: async () => [], read: async () => new Uint8Array() } },
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 0 }) },
  });
  const readOnly = await mount(ProfilePhoto, { gateway: world.gateway, subjectId: petId, name: "Sample Relative", canManage: false });
  assert.equal(readOnly.find("Image")[0].accessibilityLabel, "Profile photo of Sample Relative");
  assert.equal(readOnly.find("Action").length, 0);
  await readOnly.close();
});

test("Refresh reloads a photo that failed to load and keeps a picked one", async () => {
  const world = server({ stored: [{ id: photoId, kind: "profile", fileName: "old.jpg" }] });
  const content = world.gateway.photoContent;
  world.gateway.photoContent = async () => {
    throw new Error("Synthetic outage.");
  };
  await withProfile(world, async () => [picked], async (view) => {
    const alerts = () => view.find("Label").filter((label) => label.kind === "alert");
    await view.press("Set profile photo");
    assert.equal(view.find("Image").length, 0);
    assert.equal(alerts().length, 1);
    world.gateway.photoContent = content;
    await act(async () => view.update({ gateway: world.gateway, subjectId: petId, refreshToken: 1 }));
    assert.equal(view.find("Image").length, 1);
    assert.equal(alerts().length, 0);
    assert.ok(view.find("Action").some((action) => action.title === "Save profile photo"));
  });
});
