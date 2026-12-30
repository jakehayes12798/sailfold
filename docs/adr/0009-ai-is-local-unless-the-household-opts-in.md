# Chat uses a local model unless the household opts in to a hosted one

- Status: Accepted

## Context

A question and the records used to answer it are private. A hosted model receives whatever it is sent. A small local model is less capable and, in testing, sometimes wrote without being asked to.

## Decision

- Web chat is off until configured, and then uses a model server on the gateway's own computer. A non-loopback address or a model the server runs in the cloud is refused.
- Chat is offered a limited set of reads under the member's permissions and audit. For a write-enabled app session, the model can suggest pausing the member's reminder monitor. The Gateway holds the proposal for review. The model has no approval or write access. Chat stores no conversation and does not log the question or answer.
- Any future change made through chat must be held by the application until the member confirms it. A prompt instruction is not enough.
- A household may opt in to a hosted AI service with its own account, after being told what is sent. Hosted chat is not built. The one hosted feature built is a question about one selected pet in the phone app: it is off unless the operator configures a provider and key, the member agrees before sending, and only the question and a limited set of pet facts are sent.
- An AI assistant connected over MCP receives whatever its tool calls return. Choosing a local model for chat does not change that.

## Consequences

- Some questions still reach outside services that hold the data, such as mail search or weather.
- Local answers can be wrong; the app shows the lookups behind them, and guided questions work without a model.
- Disconnect a hosted assistant to stop it receiving records.
