import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mobileModule, mount, screen } from "./screen.mjs";
import { Gateway } from "../../mobile/src/gateway.ts";
import * as gatewayModule from "../../mobile/src/gateway.ts";
import { petDetails } from "../../packages/shared/src/petDetails.ts";

const petId = "11111111-1111-4111-8111-111111111111";
const photoId = "33333333-3333-4333-8333-333333333333";
const target = { kind: "pet", recordId: petId, title: "Fixture cat" };
const picked = (name) => ({ uri: "content://picker/" + name, name, type: "image/jpeg", size: 3 });
const photos = mobileModule("photos.ts", { "./gateway": gatewayModule });

// A home server holding photos in memory, with scripted upload failures.
function server({ failures = [], stored = [] } = {}) {
  const uploads = [];
  const calls = [];
  const gateway = {
    closed: false,
    has: () => true,
    async call(name, args) {
      calls.push([name, args]);
      if (name === "list_attachments") return stored.slice();
      if (name === "remove_attachment") stored.splice(stored.findIndex((p) => p.id === args.attachmentId), 1);
      return {};
    },
    async uploadPhoto(body) {
      const file = body.get("file");
      uploads.push(JSON.parse(body.get("metadata")));
      const failure = failures.shift();
      if (failure) throw new Error(failure);
      stored.push({ id: uploads.length === 1 ? photoId : photoId.replace(/.$/, String(uploads.length)), fileName: file.name ?? "a.jpg", caption: uploads.at(-1).caption });
      return { attachment: { id: photoId }, alreadyAttached: false };
    },
    async photoContent() {
      return { type: "image/jpeg", bytes: new Uint8Array([255, 216, 255]) };
    },
  };
  return { gateway, uploads, calls, stored };
}

// React Native's FormData takes this file shape as it is; Node's would turn it into a string.
class NativeFormData {
  parts = new Map();
  append(name, value) { this.parts.set(name, value); }
  get(name) { return this.parts.get(name); }
}

async function open(world, pick, props = {}, upload) {
  const NodeFormData = globalThis.FormData;
  globalThis.FormData = NativeFormData;
  const RecordPhotos = screen("RecordPhotos", {
    "react-native": { Image: "Image", View: "View" },
    "./gateway": gatewayModule,
    "./photos": photos,
    "./photoPicker": { photoPicker: { pick, upload, read: async () => new Uint8Array([255, 216, 255]) } },
    "./VideoPlayer": { VideoPlayer: "VideoPlayer" },
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 0 }) },
  });
  const view = await mount(RecordPhotos, { gateway: world.gateway, target, close() {}, ...props });
  return {
    ...view,
    async close() {
      await view.close();
      globalThis.FormData = NodeFormData;
    },
  };
}
const titles = (view) => view.find("Action").map((action) => action.title);
const labels = (view) => view.find("Label").map((label) => [label.children].flat().join(""));

test("picking several photos attaches each with its caption, then each can be viewed and removed", async () => {
  const world = server();
  const view = await open(world, async () => [picked("a.jpg"), picked("b.jpg")]);
  try {
    await view.press("Choose photos or videos");
    assert.equal(world.uploads.length, 0);
    await act(() => view.find("Field")[0].onChangeText("  Asleep  "));
    await view.press("Attach 2 photos");
    assert.deepEqual(world.uploads, [
      { kind: "pet", recordId: petId, caption: "Asleep" },
      { kind: "pet", recordId: petId, caption: null },
    ]);
    assert.ok(labels(view).includes("Attached 2."));
    assert.equal(view.find("Field").length, 0);

    world.stored.splice(1);
    const action = (title) => view.find("Action").find((found) => found.title === title);
    await act(() => action("View").onPress());
    assert.equal(view.find("Image")[0].source.uri, "data:image/jpeg;base64,/9j/");

    await act(() => action("Remove").onPress());
    assert.ok(!world.calls.some(([name]) => name === "remove_attachment"));
    await act(() => action("Confirm remove").onPress());
    assert.deepEqual(world.calls.find(([name]) => name === "remove_attachment")[1], { attachmentId: photoId });
    assert.ok(labels(view).includes("No photos or videos attached yet."));
  } finally {
    await view.close();
  }
});

test("cancelling the picker changes nothing", async () => {
  const world = server();
  const view = await open(world, async () => []);
  try {
    await view.press("Choose photos or videos");
    assert.equal(world.uploads.length, 0);
    assert.ok(!titles(view).some((title) => title.startsWith("Attach")));
  } finally {
    await view.close();
  }
});

test("a failed upload stays listed with its cause and retries only what failed", async () => {
  const world = server({ failures: ["", "The attachment folder is full."] });
  const view = await open(world, async () => [picked("a.jpg"), picked("b.jpg")]);
  try {
    await view.press("Choose photos or videos");
    await view.press("Attach 2 photos");
    assert.ok(labels(view).includes("The attachment folder is full."));
    assert.ok(labels(view).includes("Attached 1."));
    assert.equal(view.find("Field").length, 1);
    await view.press("Retry upload");
    assert.equal(world.uploads.length, 3);
    assert.equal(view.find("Field").length, 0);
  } finally {
    await view.close();
  }
});

test("a photo over the limit is refused without being read or sent", async () => {
  const world = server();
  const view = await open(world, async () => [{ ...picked("big.jpg"), size: photos.maxPhotoBytes + 1 }]);
  try {
    await view.press("Choose photos or videos");
    await view.press("Attach 1 photo");
    assert.equal(world.uploads.length, 0);
    assert.ok(labels(view).some((label) => label.includes("50 MB")));
  } finally {
    await view.close();
  }
});

test("a video is streamed from the phone, retried after a failure, then played", async () => {
  const world = server();
  world.gateway.videoUploadTarget = async () => ({ url: "https://home.example.invalid/api/v1/attachments/videos", headers: {} });
  world.gateway.attachmentVideo = async (id) => ({ uri: "https://home.example.invalid/api/v1/attachments/" + id + "/content", headers: {} });
  const sent = [];
  const replies = [
    { status: 400, body: '{"error":"The video upload stopped before it finished."}' },
    { status: 200, body: JSON.stringify({ attachment: { id: photoId }, alreadyAttached: false }) },
  ];
  const view = await open(
    world,
    async () => [{ uri: "content://picker/clip", name: "clip.mp4", type: "video/mp4", size: 9 }],
    {},
    async (uri, to, metadata) => {
      sent.push([uri, to.url, JSON.parse(metadata)]);
      const reply = replies.shift();
      if (reply.status === 200) world.stored.push({ id: photoId, fileName: "clip.mp4", caption: null, contentType: "video/mp4" });
      return reply;
    },
  );
  try {
    await view.press("Choose photos or videos");
    await view.press("Attach 1 video");
    assert.ok(labels(view).includes("The video upload stopped before it finished."));
    await view.press("Retry upload");
    assert.equal(sent.length, 2);
    assert.deepEqual(sent[1][2], { kind: "pet", recordId: petId, caption: null });
    assert.equal(world.uploads.length, 0);
    await act(() => view.find("Action").find((found) => found.title === "View").onPress());
    assert.equal(view.find("VideoPlayer")[0].source.uri, "https://home.example.invalid/api/v1/attachments/" + photoId + "/content");
    assert.equal(view.find("Image").length, 0);
  } finally {
    await view.close();
  }
});

test("a video over the limit is refused without being sent", async () => {
  const world = server();
  const view = await open(
    world,
    async () => [{ uri: "content://picker/big", name: "big.mp4", type: "video/mp4", size: photos.maxVideoBytes + 1 }],
    {},
    async () => assert.fail("The video must not be sent."),
  );
  try {
    await view.press("Choose photos or videos");
    await view.press("Attach 1 video");
    assert.ok(labels(view).some((label) => label.includes("500 MB")));
  } finally {
    await view.close();
  }
});

test("a video source carries the sign-in and refuses a bad identifier", async () => {
  const gateway = new Gateway("https://home.example.invalid", async () => "token", async () => new Response("{}"), () => {});
  assert.deepEqual(await gateway.videoUploadTarget(), {
    url: "https://home.example.invalid/api/v1/attachments/videos",
    headers: { Authorization: "Bearer token", "Sailfold-Platform": "android", "Cache-Control": "no-store" },
  });
  assert.equal((await gateway.attachmentVideo(photoId)).uri, "https://home.example.invalid/api/v1/attachments/" + photoId + "/content");
  await assert.rejects(gateway.attachmentVideo("../x"), /identifier is invalid/);
});

test("a read-only account can view but is offered no changes", async () => {
  const world = server({ stored: [{ id: photoId, fileName: "a.jpg", caption: null }] });
  world.gateway.has = (tool) => tool === "list_attachments";
  const view = await open(world, async () => []);
  try {
    assert.deepEqual(titles(view), ["View", "Close"]);
  } finally {
    await view.close();
  }
});

test("pet and record rows open photos only when the server lists them", async () => {
  const session = { useScreenSession: () => ({ ready: true, revision: 0 }) };
  const PetPage = screen("Pets", {
    "react-native": { Text: "Text", View: "View", Pressable: "Pressable", Image: "Image" },
    "./useAnswer": { useAnswer: () => ({ offered: false, error: "", retry() {} }) },
    "./workspaceState": session,
    "./gateway": { message: String },
  }, "PetPage");
  const visitId = "22222222-2222-4222-8222-222222222222";
  const data = {
    profile: { id: petId, name: "Fixture cat" },
    visits: [{ id: visitId, date: "2030-01-01" }],
    vaccinations: [],
    latestMeasurements: [],
  };
  assert.deepEqual(petDetails(petId).project(data).map((row) => row.photos), [
    { kind: "pet", recordId: petId },
    { kind: "visit", recordId: visitId },
  ]);
  for (const [tools, expected] of [[["get_pet_record"], 0], [["get_pet_record", "list_attachments"], 2]]) {
    const view = await mount(PetPage, {
      gateway: { has: (tool) => tools.includes(tool) },
      petId,
      open() {},
    });
    try {
      const rows = view.find("Results")[0].project(data);
      assert.equal(rows.filter((row) => row.action).length, expected);
      if (expected) {
        await act(() => rows[1].action.props.onPress());
        assert.ok([view.find("Results")[0].children].flat().filter(Boolean).length >= 1);
      }
    } finally {
      await view.close();
    }
  }
});

test("upload and download use the signed-in attachment routes and report the server's reason", async () => {
  const requests = [];
  let reply = () => new Response(new Uint8Array([1, 2]), { headers: { "content-type": "image/png" } });
  const gateway = new Gateway("https://home.example.invalid", async () => "token", async (url, options) => {
    requests.push([url, options.method, options.headers.Authorization]);
    return reply();
  }, () => {});
  assert.deepEqual(await gateway.photoContent(photoId), { type: "image/png", bytes: new Uint8Array([1, 2]) });
  await assert.rejects(gateway.photoContent("../x"), /identifier is invalid/);
  reply = () => Response.json({ error: "The photo exceeds the 50 MB upload limit." }, { status: 413 });
  await assert.rejects(gateway.uploadPhoto(new FormData()), /50 MB upload limit/);
  assert.deepEqual(requests, [
    ["https://home.example.invalid/api/v1/attachments/" + photoId + "/content", "GET", "Bearer token"],
    ["https://home.example.invalid/api/v1/attachments", "POST", "Bearer token"],
  ]);
  assert.throws(() => photos.dataUri({ type: "text/html", bytes: new Uint8Array() }), /did not return an image/);
});

test("a refused video shows the cause and next step of the server's problem", () => {
  const detail = "Synthetic cause. Synthetic next step.";
  assert.throws(
    () => photos.videoReceipt({ status: 413, body: JSON.stringify({ code: "payload_too_large", detail }) }),
    { message: detail },
  );
});

test("each upload limit is named, and an unreported size is left to the server", async () => {
  const { tooLarge, maxPhotoBytes, maxVideoBytes } = mobileModule("photos.ts", { "./gateway": gatewayModule });
  const photo = (type, size) => ({ uri: "file:fixture", name: "fixture", type, size });
  assert.equal(tooLarge(photo("image/jpeg", maxPhotoBytes)), undefined);
  assert.match(tooLarge(photo("image/jpeg", maxPhotoBytes + 1)), /50 MB/);
  assert.equal(tooLarge(photo("video/mp4", maxVideoBytes)), undefined);
  assert.match(tooLarge(photo("video/mp4", maxVideoBytes + 1)), /500 MB/);
  assert.equal(tooLarge(photo("video/mp4", null)), undefined);
});

test("after a failed upload, later actions do not show the upload still working", async () => {
  const world = server({ failures: ["Synthetic upload failure."] });
  let release;
  let picks = 0;
  const view = await open(world, () => (picks++ ? new Promise((resolve) => (release = resolve)) : Promise.resolve([picked("a.jpg")])));
  try {
    await view.press("Choose photos or videos");
    await view.press("Attach 1 photo");
    await act(async () => void view.find("Action").find((a) => a.title === "Choose photos or videos").onPress());
    assert.deepEqual(view.find("Action").filter((a) => a.busy), []);
    await act(async () => release([]));
  } finally {
    await view.close();
  }
});
