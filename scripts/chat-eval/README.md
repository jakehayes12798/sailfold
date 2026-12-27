# Local chat model evaluation

Measures how well a model served by [Ollama](https://ollama.com) picks and calls GuardianEye's tools. Results and the recommendation are in
[docs/adr/0009-ai-is-local-unless-the-household-opts-in.md](../../docs/adr/0009-ai-is-local-unless-the-household-opts-in.md).

It talks only to Ollama on this computer. It never calls the gateway or a database: tool results are the made-up
records in [scenarios.py](scenarios.py).

## Run it

Needs the .NET SDK, Python 3 (standard library only), Ollama and the models already pulled. `nvidia-smi` adds
graphics memory readings.

Export the real tool definitions and server instructions:

```powershell
$env:GUARDIANEYE_EXPORT_TOOLS = "$env:TEMP\guardianeye-tools.json"; dotnet test Sailfold.Tests --filter ChatToolExportTests
```

Run both tool sets:

```powershell
python scripts\chat-eval\evaluate.py --tools "$env:TEMP\guardianeye-tools.json" --tool-sets small --num-ctx 8192 --out "$env:TEMP\chat-eval"
```

```powershell
python scripts\chat-eval\evaluate.py --tools "$env:TEMP\guardianeye-tools.json" --tool-sets full --think off --num-ctx 28672 --out "$env:TEMP\chat-eval"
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

It prints the share of the questions in [heldout.json](heldout.json) whose needed tools were all offered, and each miss.
`--limit` tries another number of tools and `--questions` another set. Each question has `needed`, a list of groups of
interchangeable tools; one tool of every group must be offered. All names and values are made up.

The held-out set was written by a separate AI agent that had the tool descriptions but not the selector, and the selector
was committed before the set was first run. To keep the figure meaningful, do not add words to the selector to catch a
missed question. Write a new set instead. The same set is checked in CI by `ChatToolSelectorTests`.
