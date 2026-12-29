import test from "node:test";
import assert from "node:assert/strict";
import { photoList, uploadReceipt } from "../../packages/shared/src/photos.ts";

const id = "00000000-0000-4000-8000-000000000001";

test("the photo list fills in what a row leaves out and marks videos", () => {
  const [photo, video] = photoList([{ id, caption: null }, { id, contentType: "video/mp4" }]);
  assert.deepEqual(photo, {
    id,
    kind: "",
    recordId: "",
    fileName: "Photo",
    contentType: "",
    caption: "",
    addedAt: "",
    video: false,
  });
  assert.equal(video.fileName, "Video");
  assert.equal(video.video, true);
});

test("a row without an id and a reply that is not a list are refused", () => {
  assert.throws(() => photoList([{ fileName: "a.jpg" }]), /without an id.*update the app and the home server/);
  assert.throws(() => photoList([{ id: "1" }]), /without an id/);
  assert.throws(() => photoList({}), /unexpected response/);
});

test("an upload counts only when the server names the attachment and says whether it was there", () => {
  assert.deepEqual(uploadReceipt({ attachment: { id }, alreadyAttached: true }), { alreadyAttached: true });
  for (const reply of [{ alreadyAttached: false }, { attachment: {}, alreadyAttached: false }, { attachment: { id } }])
    assert.throws(() => uploadReceipt(reply), /unexpected response|did not confirm the upload/);
});
