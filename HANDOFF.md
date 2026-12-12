# RasaRoot Handoff

Read this file first. It is the resume point for a new IDE or agent. The section **Current state** is authoritative; older notes below it are background.

## Current state

Updated: 2026-12-12 after adding menu-listing search and per-listing evidence, clarification prompts, and Playwright verification.

**Implemented:** Search candidates are individual `MenuItem` listings. Each listing retains its own regional style, restaurant, description, linked evidence, and source attribution through deterministic graph lookup, vector/full-text/alias search, weighted reciprocal-rank fusion, streaming, and the UI. Claim status uses the linked listing evidence; an explicit avoided feature in that evidence is Contradicted even when there are no positive requested clues. Generic family-only requests show a focused style question. Seed evidence with no external provenance is marked and displayed as illustrative demo data. `.env` loading and a Windows setup script are also in place.

**Verified so far:**

- `RelateNativeLibraryPath` was set to the repository-local `relate-ffi/relate_ffi.dll` for build and test.
- Latest `dotnet build RasaRoot.slnx`: passed with 0 warnings/errors. Latest `dotnet test RasaRoot.slnx --no-build`: passed 7/7 tests.
- Read-only Relate CLI inspection: 21 menu listings, six restaurants, and 21 linked evidence sources. All are correctly labelled as illustrative because the seed has no external source URLs/verification metadata.
- Read-only `SHOW INDEXES`: `variant_embedding`, `variant_fulltext`, `menuitem_embedding`, `menuitem_fulltext`, and `localalias_fulltext` are all ONLINE (plus Relate's two built-in lookup indexes).
- API health returned `{"relate":"1.6.0"}` and UI `http://localhost:5204/` returned HTTP 200. API and UI are running after the final build.
- Playwright MCP on the final build: **Show me banana chips** displayed eight distinct menu listings and the question “Which banana-chip style do you mean…”. The SVG accessibility label correctly says “8 menu listings”; the inspector labels seed provenance “Illustrative demo data · not externally verified”.
- Playwright MCP detailed Kerala chip prompt: two Kaya Varuthathu listings were Match, all four sweet Sharkkara Varatti listings were Contradicted from their own evidence, and there was no clarification prompt. This confirms an avoided Sweet claim is enough by itself to contradict a sweet listing.
- Playwright MCP regression: after Banana Chips conversation context, entering `cake` showed the unsupported-dish clarification and did not reuse stale dish-family context. The browser's only current console errors are the existing development hot-reload settings 404 and Blazor `unload` Permissions Policy message; neither blocked the stream.
- Regression tests cover unsupported dish context, clue-only history, generic-family clarification, listing identity/restaurant/provenance, explicit avoid contradiction, and local-alias hybrid search.
- Startup's idempotent data update stamps unattributed `EvidenceSource` nodes with `sourceName='RasaRoot illustrative demo seed'` and `isIllustrative=true`. It also creates embeddings for each menu listing before creating its menu vector index. The existing store has been migrated by the API startup.
- Hybrid search combines menu-vector (0.50), menu-full-text (0.35), and alias (0.15) reciprocal ranks. Final candidates fuse the evidence-aware relationship ordering and hybrid ordering at equal weight, keeping multiple menu items for the same variant distinct.
- Historical pre-listing-level check: all four original `POST /api/query` scenes ran successfully. The current status semantics are listing-specific and are captured by the newer regression and Playwright checks above.
- Added `POST /api/query/stream`, a flushed server-sent event endpoint. It reports real pipeline stages, extracted constraints, candidate sets, each completed evidence path, and the final response. The existing `POST /api/query` endpoint now uses the same pipeline and remains compatible.
- The Blazor UI has Conversation and Graph Trace tabs. Graph Trace reads the stream incrementally, shows the query clues and pending candidates, then fills in evidence paths and Match/Unknown/Contradicted states as events arrive. The SVG graph expands to show family → regional variant → listing-specific attributes → menu item → evidence source, with a selectable listing inspector.
- Playwright MCP tested the stream in the VS Code browser: an initial progress event appeared while the query was still running, candidates rendered in a pending state during hybrid search, and completed paths/statuses appeared before the final explanation. All four demo scenes completed with expected primary statuses; the Donne path and linked evidence source were visible. The full graph fit the browser view after widening the trace tab.
- Streaming Graph Trace Playwright run (2026-12-11): loaded `http://localhost:5204/`, clicked **Kerala · thin & salty**, observed the Graph Trace switch to **Live** and report clue extraction while the request was still running, then saw the two completed evidence paths and final **Complete** state. Kaya Varuthathu was **Match** with the Nendran/coconut-oil/salt evidence; Sharkkara Varatti was **Unknown** with its sweet jaggery evidence. Full-page capture: `.playwright-mcp/graph-trace-kerala.png`.
- Screenshot review found literal Markdown emphasis markers in the final streamed explanation. `GraphTrace.PlainExplanation` now removes them; the Web project rebuilt with 0 warnings/errors and a repeat Playwright query showed clean answer text and a completed trace. The screenshot above is the updated capture.
- Fixed stale dish-family carryover: the previous resolver searched all chat history and could reuse an old Biryani label for a new query such as `cake`. The current message now wins; only recognized clue-only refinements inherit the most recent family, and an unrelated/unsupported message blocks older context. The model-generated family label is no longer trusted over this local validation. Standalone clue-only demo prompts still resolve from distinctive clues (for example, Kerala/coconut-oil clues resolve to Banana Chips).
- Playwright regression check reproduced the sequence from the reported bug: selected Bengaluru biryani, typed `cake`, and confirmed the trace ended in **Needs clarification** with no candidate graph and the message that this graph covers Banana Chips and Biryani. A fresh standalone **Kerala · thin & salty** demo completed successfully with the Banana Chips graph and Kaya Varuthathu evidence. Banana Chips → **The sweet one** also continues to resolve Sharkkara Varatti as Match. Error-state capture: `.playwright-mcp/cake-clarification.png`.
- After the intent fix, `dotnet build RasaRoot.slnx` passed with 0 warnings/errors. API health returned `{"relate":"1.6.0"}` and the UI returned HTTP 200. Browser messages remain the known hot-reload settings 404 and `unload` Permissions Policy warning; they do not block the query flow.
- Context inheritance is intentionally conservative: an unrecognized word in a clue-only follow-up can cause a clarification instead of inheriting an old family. Add aliases to `CulinaryVocabulary` as new supported clue terms are needed.
- The latest API health and UI GET checks returned HTTP 200; health returned `{"relate":"1.6.0"}`. The browser reported two development/runtime console messages: a hot-reload settings 404 and an `unload` Permissions Policy warning. They did not prevent the trace from completing.
- `scripts/setup.ps1` ran against the already-present Relate source and DLL. Fresh download/extraction and a fresh clone remain unverified.

**Runtime issue fixed:** the Relate `.rl` file permits one read-write open. The first API query tried to open a second writer and got `storage locked`; GraphService now opens query sessions read-only. The four API scenes then passed.

**Next:** Commit `31a4ff5` published the code, README, setup instructions, specs, and 446,464-byte persistent Relate store to public `master`; `a416459` updated this handoff. A direct link to the upstream [Relate dependency](https://github.com/relatedb/relate) is included in README. GitHub visibility, required/recommended topics, and repository description were verified. A fresh setup download check and the 1–2 minute demo video remain. The hackathon's no-changes cutoff is Dec 11, 2026, 6:00 PM PST; do not publish changes after that time.

```powershell
$env:RelateNativeLibraryPath = (Resolve-Path .\relate-ffi\relate_ffi.dll).Path
dotnet build RasaRoot.slnx
dotnet test RasaRoot.slnx
# API and UI, separate terminals:
dotnet run --project src/RasaRoot.Api
dotnet run --project src/RasaRoot.Web
```
## What RasaRoot is

An AI food-identity agent for the Relate by Neo4j Hackathon (https://relate.devpost.com/, deadline Dec 11, 2026 6:00pm PST). It resolves a generic dish name ("banana chips") to the regional variant the user means ("Kaya Varuthathu") and shows the evidence path behind the match. Full concept: `idea/plan3.md`.

Stack: ASP.NET Core Web API (.NET 8), Blazor Server, Relate.Net (embedded single-file `.rl` store), Azure OpenAI / Foundry (chat plus embeddings). The API orchestrates a fixed pipeline; it does not use a Microsoft Foundry Agent Service resource or autonomous agent runtime.

Hackathon scoring: Relate and connected context 30, functionality 25, usefulness 20, documentation and reproducibility 15, creativity 10.

## Spec files

- `.kiro/specs/rasaroot/requirements.md`
- `.kiro/specs/rasaroot/design.md`
- `.kiro/specs/rasaroot/tasks.md` (11 top-level tasks, 21 items including optional property tests)

The implementation task status is summarized in the authoritative progress table below; Task 1–9 source is present, with the final verification and submission-only actions still pending.

## Completed and verified

**Task 1: scaffold and Relate toolchain**

- Solution `RasaRoot.slnx` (the .NET 11 SDK produced `.slnx`, not `.sln`) with `src/RasaRoot.Api`, `src/RasaRoot.Web` (Blazor), `src/RasaRoot.Data`.
- `.gitignore` from `dotnet new gitignore`, plus `.env`, `*.env`, `/relate/`, `/relate-ffi/`.
- `.env.example`, `AGENTS.md`, `data/.gitkeep`.
- Relate v1.6.0 source cloned to `relate/`. Prebuilt `relate-ffi/relate_ffi.dll` (Windows x64) extracted.
- `Relate.Net` referenced by `ProjectReference` from Api and Data.
- `HealthController`: `GET /health` returns `{"relate":"1.6.0"}`. Verified on `http://localhost:5001`.
- Relate CLI installed at `%LOCALAPPDATA%\Programs\relate\relate.exe` (v1.6.0). It is on the user PATH but not in already-open shells.

## Task 2 implementation and verification

- `seed.cypher` is a MERGE-based curated graph with 2 DishFamily nodes, 6 RegionalVariant nodes, 21 MenuItem nodes, restaurants, and linked EvidenceSource nodes.
- `SeedLoader` executes the seed in one transaction, writes `descriptionEmbedding` as `CypherVector.FromSingles(...)` FLOAT32 vectors, creates variant and menu-item vector/full-text indexes plus a local-alias full-text index, and refreshes embeddings when their recorded source changes. Startup also adds illustrative provenance to unattributed demo evidence.
- `EnvFile.Load` runs before API configuration so `.env` is read while real process environment variables retain precedence.
- The 4 current tests pass against temporary stores, including seed idempotence and family/variant counts.
- A full startup generated `data/rasaroot.rl`; read-only CLI inspection reported 98 nodes, 21 MenuItem nodes, and all five application indexes ONLINE.

Earlier Task 2 concerns are resolved: the property spelling and documented dotted index keys are consistent, the vector parameter is typed, and the test store is disposed before reopening it.
## Verified hybrid search behavior in v1.6.0

The CLI version is Relate v1.6.0. `RELATE_PREVIEW=hybrid-search` and `SEARCH COMBINE` are unsupported. Current listing retrieval uses separate vector and full-text `SEARCH` queries over `menuitem_embedding` and `menuitem_fulltext`, plus `localalias_fulltext`; C# fuses those ranks with weights 0.50/0.35/0.15 (constant 60), then equally fuses the hybrid rank with deterministic graph/evidence rank. The variant indexes are retained. No preview flag is needed.
## Spec alignment

`requirements.md`, `design.md`, `tasks.md`, `Readme.md`, and this handoff now describe listing-level candidates, per-listing evidence, clarification, provenance labels, and the current menu/alias search and C# fusion. They do not require `RELATE_PREVIEW=hybrid-search`. `AGENTS.md` points to API port 5001 and UI port 5204.
## Task progress

| Task | State |
|---|---|
| 1 | Done |
| 2 | Implemented and verified; store migration and all five app indexes inspected; 7/7 tests pass |
| 3 | Done |
| 4 | Implemented; no-key local intent and configured Azure path present |
| 5 | Implemented; individual menu listings are ranked with listing evidence and restaurant metadata |
| 6 | Implemented and exercised through the v1.6.0 FFI; menu vector/full-text and local-alias indexes are used |
| 7 | Done; Kaya Varuthathu ranks first for the detailed Kerala banana-chip scene |
| 8 | Implemented; statuses are based on each linked listing's evidence and avoided attributes |
| 9 | Implemented and browser-tested with Playwright MCP; listing details, source labels, clarification, and streaming verified |
| 10 | Final build, 7/7 tests, read-only store/index inspection, API health, and Playwright flows passed |
| 11 | README and setup script added; topics, code, and store published; fresh setup download and demo video remain |

Optional FsCheck properties are not implemented. Seven xUnit tests currently pass: four seed-loader tests plus three improvement/regression tests.
## Verification commands

PowerShell, from `C:\Users\daniel.thomas.samuel\RelateHack\Rasaroot`:

```powershell
$env:RelateNativeLibraryPath = "$PWD\relate-ffi\relate_ffi.dll"
dotnet build RasaRoot.slnx
dotnet test RasaRoot.slnx

# Run the API (port 5001), then:
Invoke-WebRequest http://localhost:5001/health | Select-Object -ExpandProperty Content

# Inspect the seeded store
& "$env:LOCALAPPDATA\Programs\relate\relate.exe" --database data\rasaroot.rl --read-only --mode table 'MATCH (v:RegionalVariant) RETURN v.name ORDER BY v.name'
& "$env:LOCALAPPDATA\Programs\relate\relate.exe" --database data\rasaroot.rl --read-only --mode table 'SHOW INDEXES'
```

Expected: build and tests pass, health returns `{"relate":"1.6.0"}`, six variants and 21 menu listings are present, and five application indexes are ONLINE (three FULLTEXT, two VECTOR).

## Environment notes

- The local, Git-ignored `.env` contains the Foundry runtime settings. Azure CLI identified resource group `ai-103-prepare`, resource `maf-learn-resource`, project `maf-learn`, endpoint `https://maf-learn-resource.openai.azure.com`, chat deployment `gpt-6.2-astra`, and embedding deployment `text-embedding-3-small`. API restart generated Azure embeddings, and the streaming chat calls completed. The key is intentionally kept only in `.env`; never copy it into this handoff or commit `.env`.
- The code uses `AzureOpenAIClient` with API-key authentication and the Azure OpenAI resource endpoint. It does not currently use a project-scoped endpoint or Entra authentication. `EnvFile.Load` reads `.env` at API startup; non-empty process environment variables override it. If endpoint or key is empty, local deterministic intent and embedding fallbacks are used.
- `.env` contains only Foundry runtime settings. `RELATE_PREVIEW` is optional and omitted. Set `RelateNativeLibraryPath` in PowerShell before building; `.env` and MSBuild do not use it.
- Set `RelateNativeLibraryPath` before building; the Relate.Net project reference needs it to copy the DLL beside the output. Use the repository-local `relate-ffi/relate_ffi.dll` path on this machine and update it on another machine.
- The API listens on `http://localhost:5001` (changed from 5000 because a stale process held it).
- On PowerShell, wrap Cypher in single quotes. `$param` inside double quotes gets expanded. Backticks in index option keys need escaping (a double backtick) inside double-quoted strings.
- `Relate.Net` is not on NuGet. The `relate/` clone must sit outside `src/`.

## Reproducibility gap

`.gitignore` excludes `/relate/` and `/relate-ffi/`. `scripts/setup.ps1` clones Relate v1.6.0 and downloads/extracts the Windows x64 FFI archive; the script was smoke-run with existing local files. A fresh download still needs verification.

## Hackathon submission checklist

- [x] Public GitHub repo with required `relate` topic and recommended `relate-neo4j-hackathon` topic; repository description set
- [x] README answers the template points: use case and graph links, single-file mode and rationale, setup/run, and store path
- [x] `data/rasaroot.rl` committed as the persistent store judges can inspect
- [x] Working code and store published so judges can clone and run; local API scenes were verified
- [ ] 1 to 2 minute demo video (the four scenes in `idea/plan3.md`)

## Optional improvements

- Expose the graph to the agent over `relate serve --mcp stdio --database data/rasaroot.rl --read-only`. Graph context for agents is the hackathon theme.
- Use the Relate ontology preview (`RELATE_PREVIEW=ontology`), valid in v1.6.0, to document the schema.
