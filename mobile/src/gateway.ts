import { isUuid } from "@sailfold/shared/validation";
import { readActionProposal } from "@sailfold/shared/actions";
import {
  GatewayClient,
  GatewayError,
  SessionError,
  jsonBody,
  object,
  type Send,
} from "@sailfold/shared/client";
import type { HealthBatch } from "./healthSync.ts";
import type { UsageBatch } from "./usageSync.ts";

export * from "@sailfold/shared/client";

function recordingPath(id: string) {
  if (!isUuid(id))
    throw new GatewayError(
      "The recording identifier is invalid. Refresh the list before reviewing or playing this recording.",
    );
  return "/api/v1/mobile/recordings/" + id;
}

const chatPath = "/api/v1/mobile/chat";
export const chatQuestionLimit = 600;

export type MobileChatSource = {
  tool: string;
  arguments: string;
  records: string;
  truncated: boolean;
  failed: boolean;
};

/** The shared client signed in with the phone's access token, plus the routes only the phone app calls. */
export class Gateway extends GatewayClient {
  private readonly accessToken: () => Promise<string>;

  constructor(
    origin: string,
    token: () => Promise<string>,
    send: Send,
    invalidate: (reason: string) => void,
  ) {
    super({ kind: "bearer", origin, token }, send, invalidate, {
      name: "Sailfold mobile",
      version: "0.1.0",
    });
    this.accessToken = token;
  }

  /** Reports whether chat is configured, including on older Gateways that have no chat route. */
  async chatStatus(signal: AbortSignal) {
    const status = object(await this.request(chatPath, "GET", undefined, jsonBody, undefined, {
      missing: { enabled: false },
      signal,
    }));
    return {
      enabled: status.enabled === true,
      problem: typeof status.problem === "string" ? status.problem : undefined,
    };
  }

  /** Asks one question and decodes the answer with the source information the Gateway returned. */
  async askChat(question: string, signal: AbortSignal) {
    const result = object(await this.request(chatPath, "POST", JSON.stringify({ question }), jsonBody, undefined, {
      timeoutMs: 610000,
      signal,
    }));
    const answer = result.answer;
    if (typeof answer !== "string" || !answer.trim() || !Array.isArray(result.sources))
      throw new GatewayError("The home server sent an incomplete chat answer. Retry the question.");
    const sources = result.sources.map((source: unknown): MobileChatSource => {
      const { tool, records, arguments: args, truncated, failed } = object(source);
      if (typeof tool !== "string" || typeof records !== "string" || typeof args !== "string" ||
          typeof truncated !== "boolean" || typeof failed !== "boolean")
        throw new GatewayError("The home server sent an unreadable chat source. Retry the question.");
      return { tool, records, arguments: args, truncated, failed };
    });
    const proposal = result.proposal == null ? undefined : readActionProposal(
      result.proposal, "The home server sent an invalid or expired proposal. Ask again to review a fresh request.",
    );
    return { answer, sources, proposal };
  }

  importHealthSummaries(batch: HealthBatch, beforeSend: () => Promise<void>) {
    return this.upload("/api/v1/health/connect/import", batch, beforeSend);
  }

  importAppUsage(batch: UsageBatch, beforeSend: () => Promise<void>) {
    return this.upload("/api/v1/wellness/usage/import", batch, beforeSend);
  }

  private upload(path: string, batch: object, beforeSend: () => Promise<void>) {
    return this.request(
      path,
      "POST",
      JSON.stringify(batch),
      jsonBody,
      beforeSend,
    );
  }

  /** Reports whether this Gateway and account can upload and play recordings. */
  async recordingFeatures() {
    const result = object(
      await this.request(
        "/api/v1/mobile/recordings/capabilities",
        "GET",
        undefined,
        jsonBody,
        undefined,
        { missing: { upload: false, playback: false } },
      ),
    );
    return {
      upload: result.upload === true,
      playback: result.playback === true,
    };
  }

  /** Attaches one photo to a pet or pet record; the server keeps one copy of an identical photo per record. */
  uploadPhoto(body: FormData) {
    return this.request("/api/v1/attachments", "POST", body, jsonBody, undefined, {
      timeoutMs: 120000,
    });
  }

  /** Downloads one attached photo into memory, so that no copy is written to the phone. */
  async photoContent(id: string) {
    if (!isUuid(id))
      throw new GatewayError(
        "The photo identifier is invalid. Close the photos and open them again.",
      );
    return (await this.request(
      "/api/v1/attachments/" + id + "/content",
      "GET",
      undefined,
      undefined,
      undefined,
      {
        timeoutMs: 120000,
        read: async (response) => ({
          type: response.headers.get("content-type") ?? "",
          bytes: new Uint8Array(await (response as Response).arrayBuffer()),
        }),
      },
    )) as { type: string; bytes: Uint8Array };
  }

  /** Returns the authenticated source for the native player; no bytes are cached by the app. */
  recordingAudio(id: string) {
    return this.signedSource(recordingPath(id) + "/audio");
  }

  /** The same kind of source for an attached video, which the player streams and seeks in ranges. */
  async attachmentVideo(id: string) {
    if (!isUuid(id))
      throw new GatewayError(
        "The video identifier is invalid. Close the videos and open them again.",
      );
    return this.signedSource("/api/v1/attachments/" + id + "/content");
  }

  /** Where the phone streams a picked video, with the sign-in it must send. */
  async videoUploadTarget() {
    const { uri, headers } = await this.signedSource("/api/v1/attachments/videos");
    return { url: uri, headers };
  }

  /** Gives the explicit Android collector the signed upload target for this session. */
  locationReportTarget() {
    return this.signedSource("/api/v1/mobile/location");
  }

  private async signedSource(path: string) {
    const uri = this.origin + path;
    if (this.closed) throw new SessionError();
    const access = await this.accessToken();
    if (!access || this.closed) throw new SessionError();
    return {
      uri,
      headers: {
        Authorization: "Bearer " + access,
        "Sailfold-Platform": "android",
        "Cache-Control": "no-store",
      },
    };
  }

  /** Uploads one shared file for server-side review; nothing is saved yet. */
  previewRecording(body: FormData) {
    return this.request(
      "/api/v1/mobile/recordings/preview",
      "POST",
      body,
      jsonBody,
      undefined,
      { timeoutMs: 120000 },
    );
  }

  /** Saves a previewed recording; the server stores identical audio once. */
  confirmRecording(draftId: string) {
    return this.request(
      recordingPath(draftId) + "/confirm",
      "POST",
      undefined,
      jsonBody,
    );
  }

  /** Cancels a preview. A preview that is already gone counts as cancelled. */
  async discardRecording(draftId: string) {
    await this.request(
      recordingPath(draftId),
      "DELETE",
      undefined,
      undefined,
      undefined,
      { missing: null },
    );
  }
}
