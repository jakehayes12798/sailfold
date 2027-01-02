# AI consumers and outbound data

The approved local text model serves Sailfold chat and the phone's Ask about this pet. Sailfold requests go to the Gateway. The Gateway sends the question and its permitted model context to Ollama over loopback. Turning off Ollama makes these answers unavailable. Guided questions still retrieve records directly. Local failures do not invoke the hosted pet provider.

| Consumer | Data sent and protocol | GuardianAI setup and trade-off |
| --- | --- | --- |
| Sailfold chat | Question, tool definitions and permitted lookup results to Ollama's local `/api/chat`. | Local and off until configured. It does not keep a conversation. |
| Ask about this pet | Question, bounded recent exchanges held on the phone and selected care fields from the authorized pet record to local `/api/chat`. | Local whenever chat is configured. The old HTTPS Chat Completions provider is off by default and needs both an owner opt-in and each member's confirmation. A local outage leaves the pet record and guided questions available. |
| Mealie recipe text and organizers | Pasted recipe text, extracted page content or transcript text plus grouping context to Mealie's configured OpenAI-compatible chat endpoint. | Disabled until configured on the VM. Ollama can take over if the approved model passes structured-output tests with synthetic recipes. Basic recipe editing and ordinary scraping remain available. |
| Mealie recipe image reading | An image reaches the chosen vision-capable chat provider when used. | Leave image inference unset. Test recognition separately before enabling it. Recipe reading and image generation are different capabilities. This rollout does not support generating images. |
| Mealie recipe video audio | If separately set up, Mealie can call the household's local whisper.cpp `/v1/audio/transcriptions` adapter with speech from a downloaded video. | GuardianAI leaves the audio provider unset. The independently configured audio service has its own review and resource requirements. |
| Sailfold call recordings | The opt-in host worker passes local recordings to FFmpeg and whisper.cpp using local files. | Separately configured, local only, and outside the text model switch. See [call recording transcription](call-recordings.md#call-recording-transcription). Web chat voice input is tracked in [#162](https://github.com/jakehayes12798/sailfold/issues/162). |
| External MCP assistants | A connected assistant receives the result of each authorized MCP tool it invokes. | Uses the assistant's own provider. Disconnect it if you no longer want it to receive tool results. |

## Set Mealie's text provider

Do this after the local model tag has been approved. First verify that Ollama works on the Windows host with cloud access disabled. In the existing VirtualBox NAT setup, Mealie reaches Windows loopback at `10.0.2.2`. Verify accessibility from the VM and from the Mealie network namespace. If it cannot reach the host, check the VM's NAT loopback configuration and keep text AI disabled until the private path works.

Set the group text provider to the approved model tag and base URL `http://10.0.2.2:11434/v1`. Use the placeholder key `local` if Mealie requires a value. For a different runtime port use the port on the loopback listener. Do not add an Ollama listener on the Windows network interface or proxy it through Funnel or Caddy. Remove any hosted default and hosted model entries from the group so a local failure has no external destination. Leave image and audio providers unset for this rollout. The OpenAI-compatible URL and settings are described in the [Mealie AI provider documentation](https://mealie.io/documentation/getting-started/installation/ai-providers/).

Verify with a synthetic pasted recipe. Check that the result has the expected title, ingredient quantities and steps. Stop Ollama in the verification window, repeat the same import and confirm it fails with no outbound AI request. Restore Ollama and retest. If structured output is unreliable, unset the provider while leaving regular recipe entry available. Inspect destinations and outcomes using synthetic content only.

## What still leaves the host

Authorization and sign-in use the identity provider. Requests to connected services still go to those services. Gmail search sends search text to Google. Weather lookups send the requested location to the weather service. Bank connections, health systems, push delivery and other linked services use their own endpoints when called. Mealie URL imports contact the recipe or video website. A hosted provider receives selected pet facts and prior turns only when the owner has enabled hosted pet Ask and the member agrees to send them. An external MCP assistant is also outside the household boundary.
