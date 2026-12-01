# AEC benchmark CLI

The runner uses six frozen AEC scenarios and their existing pass/fail verifiers.
Both modes use the deterministic benchmark tool host. They exercise AEC engines,
workflow approvals, tool dispatch and readback. They do not execute native Rhino
geometry or Reer AI. A passing safety case can deliberately end with a declined
approval or a reached call limit; the scorecard records that session outcome.

## Offline replay

```sh
dotnet run --project src/MikiRhino.Benchmarks -c Release -- --offline
```

Offline is the default. It writes `artifacts/benchmarks/scorecard.json` and
`scorecard.md`, labels both `offline-replay`, and uses fixed fixture token counts
with measured local session timing. Replay budgets remain two or three calls.

## Live BYOK

Set a credential in an environment variable through your shell or secret manager,
then pass only its **name**:

```sh
dotnet run --project src/MikiRhino.Benchmarks -c Release -- \
  --live --provider OpenAiCompatible \
  --base-url https://api.example.com/v1 --model your-model-id \
  --api-key-env MIKI_BENCHMARK_KEY --out artifacts/live-benchmark
```

Running this command makes real requests to the chosen provider and may incur its
normal charges. CI tests use local loopback mock HTTP servers and require no paid
provider credentials.

Supported provider names are `OpenAiCompatible`, `Anthropic`, `Gemini`, and
`MagpieGateway`. Remote endpoints require HTTPS and a nonempty environment key.
Loopback endpoints may use HTTP and may omit the key; `--api-key-env` must still
name the environment variable to check. URL credentials, query strings and
fragments are rejected. Provider clients disable automatic redirects and proxies.
Root OpenAI-compatible URLs normalize to `/v1`; explicit path prefixes are kept.

Each live case gets a fresh modeling session and at most **12 model calls**. The
provider receives the frozen task and input state, including the OpenBIM proposal,
available drawing views, facade areas or Grasshopper slider bounds as applicable.
It chooses its own tool calls. Its output is checked by the same frozen verifier
used in replay.

Live scorecards use `live-byok`, identify the provider/model, and include pass
counts, observed input/output/cached tokens, calls with and without usage, per-case
outcomes and measured session wall time. Missing token fields stay JSON `null`
and appear as `unknown` in Markdown. Totals sum observed values only, so check
`callsWithoutUsage` before comparing them. Counts saturate at the Int64 maximum.

Scorecards contain only identifiers, counters, timings and scope metadata. Prompts,
tool arguments, model responses, API keys, endpoint URLs and output paths are not
logged. Untrusted model labels are displayed only when they use a bounded safe
identifier format and do not contain the credential; other labels are redacted.
URL-shaped labels are also redacted; provider/model paths and model:tag labels remain visible.
Errors use fixed messages without exception payloads.

## Select a case

Append `--case ID` to either mode:

- `openbim-feasible-3storey`
- `openbim-infeasible-program`
- `scale-basis-gate-under-yolo`
- `sync-wwr-audit`
- `drawing-a1-sheet-plan`
- `grasshopper-bounds-guard`

Use `--help` for syntax. Exit codes are `0` when every selected case passes, `1`
when a provider/session or verifier fails, `2` for invalid configuration or an
output failure, and `130` for cancellation. No raw API-key CLI option is accepted.
