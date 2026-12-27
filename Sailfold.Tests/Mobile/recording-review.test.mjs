import assert from "node:assert/strict";
import { test } from "node:test";
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { act, mount, mobileModule, screen } from "./screen.mjs";
import { Gateway } from "../../mobile/src/gateway.ts";

const ts = createRequire(new URL("../../mobile/package.json", import.meta.url))(
  "typescript",
);
const draftId = "10000000-0000-4000-8000-000000000001";
const subjectId = "10000000-0000-4000-8000-000000000002";
const storingId = "10000000-0000-4000-8000-000000000003";
const preview = {
  draftId,
  subjectId,
  subject: "Synthetic pet",
  fileName: "fixture.wav",
  consentReminder: "Check that sharing the recording is appropriate.",
  expiresAt: "2099-01-01T00:00:00Z",
};
const origin = "https://gateway.example.test";

// React Native's FormData keeps the appended value. Node's would turn a file part into a string.
class DeviceFormData {
  parts = [];
  append(name, value) {
    this.parts.push([name, value]);
  }
  get(name) {
    return this.parts.find(([key]) => key === name)?.[1];
  }
  entries() {
    return this.parts;
  }
}

test("the audio review transport uses fixed paths on the authenticated Gateway", async () => {
  const calls = [];
  const gateway = new Gateway(
    origin,
    async () => "fixture-token",
    async (url, options) => {
      calls.push([url, options]);
      if (url.endsWith("capabilities"))
        return new Response("", { status: 404 });
      return Response.json(preview);
    },
    () => {},
  );
  assert.deepEqual(await gateway.recordingFeatures(), {
    upload: false,
    playback: false,
  });
  const form = new FormData();
  form.append("metadata", "{}");
  await gateway.previewRecording(form);
  assert.equal(calls[1][0], origin + "/api/v1/mobile/recordings/preview");
  assert.equal(calls[1][1].body, form);
  assert.equal(calls[1][1].headers.Authorization, "Bearer fixture-token");
  assert.equal(calls[1][1].headers["Content-Type"], undefined);
  assert.equal(calls[1][1].headers["MCP-Protocol-Version"], undefined);
  assert.throws(() => gateway.confirmRecording("../untrusted"), /invalid/);
  assert.equal(calls.length, 2);
});

test("review sends only on explicit tap and a receipt must match the reviewed subject", async () => {
  const requests = [];
  const notices = [];
  let matching = false;
  const reviewHelpers = mobileModule("recordingReviewData.ts", {
    "expo-file-system": {
      File: class {
        stream() {
          return new ReadableStream({
            start(controller) {
              controller.enqueue(new Uint8Array([82, 73, 70, 70]));
              controller.close();
            },
          });
        }
      },
    },
  });
  const source = {
    uri: "content://example.test/recording",
    name: "fixture.wav",
    type: "audio/wav",
  };
  const RecordingReview = screen("RecordingReview", {
    "./recordingReviewData": reviewHelpers,
    "./recordingShares": {
      recordingShares: { uploadSource: async () => source },
    },
  });
  const nodeFormData = globalThis.FormData;
  globalThis.FormData = DeviceFormData;
  const view = await mount(RecordingReview, {
    id: "local-fixture",
    gateway: {
      previewRecording: async (body) => {
        requests.push([
          "preview",
          JSON.parse(body.get("metadata")),
          body.get("file").name,
        ]);
        return preview;
      },
      confirmRecording: async (id) => {
        requests.push(["confirm", id]);
        return {
          recording: {
            id: storingId,
            subjectId: matching ? subjectId : storingId,
          },
          alreadyImported: false,
        };
      },
      discardRecording: async (id) => {
        requests.push(["discard", id]);
      },
    },
    saved: async (text) => {
      notices.push(text);
    },
    title: "Audio draft 1",
    discarding: false,
    discard: () => {},
    opensItself: true,
  });
  try {
    assert.deepEqual(requests, []);
    await view.press("Review on home server");
    assert.deepEqual(requests, [
      ["preview", { subject: "", counterparty: "" }, "fixture.wav"],
    ]);
    // Closing the modal keeps the server review, so reopening returns to it.
    await view.press("Not now");
    assert.equal(view.find("DecisionModal").length, 0);
    await act(async () => view.find("Waiting")[0].review());
    assert.equal(requests.length, 1);
    await view.press("Cancel review");
    assert.deepEqual(requests.at(-1), ["discard", draftId]);
    await view.press("Review on home server");
    await view.press("Confirm and save recording");
    assert.deepEqual(notices, []);
    assert.ok(view.find("Label").some((label) => label.kind === "alert"));
    matching = true;
    await view.press("Confirm and save recording");
    assert.deepEqual(notices, ["Recording saved."]);
  } finally {
    globalThis.FormData = nodeFormData;
    await view.close();
  }
});

test("recording requests surface the Gateway's own cause and next step, and a missing preview cancels cleanly", async () => {
  const reason =
    "That recording preview is expired or unavailable to this session. Preview the audio again before saving.";
  const gateway = new Gateway(
    origin,
    async () => "fixture-token",
    async (_url, options) =>
      options.method === "DELETE"
        ? new Response("", { status: 404 })
        : Response.json({ error: reason }, { status: 404 }),
    () => {},
  );
  await assert.rejects(gateway.confirmRecording(draftId), (error) => {
    assert.equal(error.message, reason);
    return true;
  });
  await gateway.discardRecording(draftId);
  const generic = new Gateway(
    origin,
    async () => "fixture-token",
    async () => new Response("<html>proxy</html>", { status: 502 }),
    () => {},
  );
  await assert.rejects(
    generic.confirmRecording(draftId),
    /Gateway HTTP 502\. Check gateway availability/,
  );
});

// expo/fetch's own serializer, so the test sees what would be sent from a device.
function expoMultipart() {
  const source = readFileSync(
    new URL(
      "../../mobile/node_modules/expo/src/winter/fetch/convertFormData.ts",
      import.meta.url,
    ),
    "utf8",
  );
  const { outputText } = ts.transpileModule(source, {
    compilerOptions: {
      module: ts.ModuleKind.CommonJS,
      target: ts.ScriptTarget.ES2022,
    },
  });
  const exports = {};
  new Function("require", "exports", outputText)(() => ({}), exports);
  return exports.convertFormDataAsync;
}

test("an upload is built without a Blob from bytes and keeps the name, type and audio", async () => {
  const chunks = [new Uint8Array([82, 73]), new Uint8Array([70, 70])];
  const { recordingForm } = mobileModule("recordingReviewData.ts", {
    "expo-file-system": {
      File: class {
        stream() {
          return new ReadableStream({
            start(controller) {
              for (const chunk of chunks) controller.enqueue(chunk);
              controller.close();
            },
          });
        }
      },
    },
  });
  const native = { Blob: globalThis.Blob, FormData: globalThis.FormData };
  // As on Android: a Blob cannot be built from bytes, and FormData keeps the value it is given.
  globalThis.Blob = class extends native.Blob {
    constructor(parts = [], options) {
      if (parts.some((part) => typeof part !== "string"))
        throw new Error(
          "Creating blobs from 'ArrayBuffer' and 'ArrayBufferView' are not supported",
        );
      super(parts, options);
    }
  };
  globalThis.FormData = DeviceFormData;
  try {
    const form = await recordingForm(
      {
        uri: "content://example.test/recording",
        name: "synthetic call.wav",
        type: "audio/wav",
      },
      " Synthetic pet ",
      "",
    );
    const { body } = await expoMultipart()(form, "boundary");
    const sent = new TextDecoder().decode(body);
    assert.match(sent, /name="file"; filename="synthetic%20call\.wav"\r\n/);
    assert.match(sent, /content-type: audio\/wav\r\n\r\nRIFF\r\n/);
    assert.match(sent, /\{"subject":"Synthetic pet","counterparty":""\}/);
  } finally {
    Object.assign(globalThis, native);
  }
});
