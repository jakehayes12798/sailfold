# Local chat model evaluation

Measures how well a model served by [Ollama](https://ollama.com) picks and calls Sailfold's tools. Results and the recommendation are in
[docs/adr/0009-ai-is-local-unless-the-household-opts-in.md](../../docs/adr/0009-ai-is-local-unless-the-household-opts-in.md).

It talks only to Ollama on this computer. It never calls the gateway or a database: tool results are the made-up
records in [scenarios.py](scenarios.py).

## Run it

Needs the .NET SDK, Python 3 (standard library only), Ollama and the models already pulled. `nvidia-smi` adds
graphics memory readings.

Export the real tool definitions and server instructions:

```powershell
$env:SAILFOLD_EXPORT_TOOLS = "$env:TEMP\sailfold-tools.json"; dotnet test Sailfold.Tests --filter ChatToolExportTests
```

Run both tool sets:

```powershell
python scripts\chat-eval\evaluate.py --tools "$env:TEMP\sailfold-tools.json" --tool-sets small --num-ctx 8192 --out "$env:TEMP\chat-eval"
```

```powershell
python scripts\chat-eval\evaluate.py --tools "$env:TEMP\sailfold-tools.json" --tool-sets full --think off --num-ctx 28672 --out "$env:TEMP\chat-eval"
```

The full set takes much longer on an 8 GB card. `qwen3.5:4b` needs `--num-ctx 40960` for the full set; at 28672 Ollama
rejects some requests as too long. `--models`, `--only <scenario id>` and `--think` narrow a run.

## Reading the results

Each configuration writes a JSON file with every tool call, its arguments, token counts, times and the final
answer, and a one-row Markdown summary. The answer checks are text patterns, so read the transcript of each failure
before trusting the score.

- `full`: every tool the gateway registers (Media and Smart Home off), including host-only ones a remote client is
  never offered, with the gateway's server instructions.
- `small`: the 30 tools listed in `SMALL_TOOL_SET`, with only the short chat rules. It stands in for a chat that
  offers a few Lenses at a time; choosing those Lenses is what `selected` does.
- `selected`: the read tools the gateway's selection offers for each question
  ([ChatToolSelector.cs](../../Sailfold.Gateway/ChatToolSelector.cs)). The write scenarios are skipped, since no write
  tool is offered.

## Measure the tool selection

Needs only the .NET SDK and Python; no model is involved:

```powershell
python scripts\chat-eval\selection.py
```

The report shows which [synthetic questions](heldout.json) passed by category and names each missing or forbidden
offer. Each question's `needed` groups contain interchangeable tools, so each group needs at least one offer.
Optional `forbidden` lists tools that must never be offered in that case. Optional `profile` selects the synthetic
member's access level, app session and Lens permissions. The default profile is an adult read member in the web app.
Use `--limit` to try another tool limit or `--questions` for another file.

CI checks at least 95% of positive cases, at least one successful explicit case for every eligible read and zero
forbidden offers. The current held-out figure was measured on a set that was also used to tune the selector: its misses on the
expanded set led to the verb-inflection change. Do not read it as an independent result; that needs a fresh set written
without sight of the selector. See the [MCP inventory](../../docs/mcp-tools.md#guardianai-chat-eligibility) for chat eligibility
and provider effects. Preserve the held-out set when making general selector improvements, then use a fresh
independent set to validate the improvement.
