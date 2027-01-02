import { GatewayClient, jsonBody, object, rows, type Send } from '@sailfold/shared/client';
import { readActionProposal, type ReviewedAction } from '@sailfold/shared/actions';
import { uploadReceipt } from '@sailfold/shared/photos';
import { isVideo } from './photos/model.ts';
import { csrfHeader } from './session.ts';

/** Where a new photo or video goes, as `POST /attachments` reads it. */
export type PhotoTarget = { kind: string; recordId: string; caption?: string };

/** A 50 MB photo on a slow connection takes far longer than a question does. */
const uploadTimeoutMs = 5 * 60 * 1000;
/** A 500 MB video over a home connection from outside can take much longer still. */
const videoUploadTimeoutMs = 60 * 60 * 1000;

/** Whether free-text questions are on, and what is wrong with the settings when they were refused. */
export type ChatState = { enabled: boolean; problem?: string };

/** An answer from the household's own model, with the lookups it came from. */
export type ChatAnswer = {
  answer: string;
  sources: Array<{ tool: string; arguments: string; records: string; truncated: boolean; failed: boolean }>;
  proposal?: ReviewedAction;
};

export const chatQuestionLimit = 600;

/** Longer than the longest answer the Gateway can be set to wait for, so its own message arrives first. */
const chatTimeoutMs = 11 * 60 * 1000;

/** The shared Gateway client plus what only a browser does: send a file the member chose, and use the web chat. */
export class WebGateway extends GatewayClient {
  async chatState(): Promise<ChatState> {
    const answer = object(await this.request('/api/v1/web/chat', 'GET', undefined, jsonBody));
    return { enabled: answer.enabled === true, problem: typeof answer.problem === 'string' ? answer.problem : undefined };
  }

  /** Asks one question. The Gateway can return a pending action for the member to review. */
  async ask(question: string): Promise<ChatAnswer> {
    const answer = object(
      await this.request('/api/v1/web/chat', 'POST', JSON.stringify({ question }), jsonBody, undefined, {
        timeoutMs: chatTimeoutMs,
      }),
    );
    return {
      answer: String(answer.answer ?? ''),
      sources: rows(answer.sources).map((source) => ({
        tool: String(source.tool),
        arguments: String(source.arguments),
        records: String(source.records),
        truncated: source.truncated === true,
        failed: source.failed === true,
      })),
      ...(answer.proposal == null ? {} : {
        proposal: readActionProposal(answer.proposal, 'The home server returned an invalid or expired proposal. Ask again to review a fresh request.'),
      }),
    };
  }

  /**
   * Attaches a photo or video. The browser sends a chosen file from disk, so it is never held whole in memory. It goes through the same session handling and CSRF header as every other request, and the
   * Gateway's own refusal text is what the member reads.
   *
   * @returns Whether the same file was already on that record, so nothing was added.
   */
  async upload(file: File, target: PhotoTarget): Promise<boolean> {
    const form = new FormData();
    form.append('metadata', JSON.stringify(target));
    form.append('file', file, file.name);
    const video = isVideo(file);
    const answer = await this.request(video ? '/api/v1/attachments/videos' : '/api/v1/attachments', 'POST', form, jsonBody, undefined, {
      timeoutMs: video ? videoUploadTimeoutMs : uploadTimeoutMs,
    });
    return uploadReceipt(answer).alreadyAttached;
  }
}

/**
 * The Gateway client for a signed-in browser. It calls same-origin paths with the session cookie, which the page cannot
 * read, and proves the request came from this app with the CSRF token. `expired` runs when the session is gone.
 */
export function webGateway(csrfToken: string, expired: () => void, send: Send = (url, options) => fetch(url, options)) {
  return new WebGateway({ kind: 'cookie', headers: () => ({ [csrfHeader]: csrfToken }) }, send, expired, {
    name: 'Sailfold web',
    version: '0.1.0',
  });
}
