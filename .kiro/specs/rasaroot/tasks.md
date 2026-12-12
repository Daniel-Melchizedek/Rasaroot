# Implementation Plan: RasaRoot

## Overview

Eight incremental tasks build the project from toolchain setup through to hackathon-ready submission. Each task produces working, integrated code before the next begins. Property-based tests (FsCheck) are sub-tasks placed immediately after the component they validate so failures surface early.

## Tasks

- [x] 1. Repo scaffold and Relate toolchain setup
  - Create the `.NET 8` solution `RasaRoot.sln` with three projects: `RasaRoot.Api` (ASP.NET Core Web API), `RasaRoot.Web` (Blazor Server), and `RasaRoot.Data` (class library)
  - Run `dotnet new gitignore` at the solution root to generate `.gitignore`
  - Create `.env.example` with placeholder entries: `AZURE_OPENAI_ENDPOINT`, `AZURE_OPENAI_API_KEY`, `AZURE_OPENAI_DEPLOYMENT_NAME`, optional `RELATE_PREVIEW=ontology`, `RelateNativeLibraryPath`
  - Clone Relate v1.6.0 (`git clone --branch v1.6.0 --depth 1 https://github.com/relatedb/relate.git relate`) and extract `relate_ffi.dll` for Windows x64 to `relate-ffi/`
  - Add `ProjectReference` to `../relate/clients/dotnet/src/Relate.Net/Relate.Net.csproj` in `RasaRoot.Api.csproj` and `RasaRoot.Data.csproj`
  - Set `RelateNativeLibraryPath` explicitly before building so the Relate.Net project reference can copy the native DLL
  - Create `AGENTS.md` at the solution root with the standard Relate toolchain setup block (clone step, FFI extraction, ProjectReference, env var)
  - Implement `HealthController`: `GET /health` opens the Relate store and returns `{ "relate": "<engine version>" }`
  - Log that stable vector and full-text `SEARCH` queries are fused in C#; do not use unsupported `RELATE_PREVIEW=hybrid-search`
  - _Requirements: 1.1, 1.2, 1.3, 1.4, 1.5, 1.6, 1.7_

- [x] 2. Graph schema and curated seed data
  - Create `RasaRoot.Data` project with `seed.cypher` containing `MERGE` statements for all 11 node types, all 10 relationship types, and the full dataset: 2 DishFamily nodes, 6 RegionalVariant nodes, relevant Place / Ingredient / PreparationMethod / Texture / FlavorProfile / LocalAlias nodes, 20–30 MenuItem nodes each linked to at least one Restaurant and one EvidenceSource
  - Implement `SeedLoader.cs`: opens `data/rasaroot.rl`, executes `seed.cypher` in a write transaction using idempotent `MERGE` statements
  - Add idempotent index creation for regional-variant and menu-item vector indexes, menu-item and regional-variant full-text indexes, and local-alias full-text index, using backticks for dotted index-config keys
  - Add embedding generation in `SeedLoader` for RegionalVariant and MenuItem descriptions with the configured 1536-dimensional embedding provider
  - Mark seed EvidenceSource records without external provenance as illustrative and display that status in the UI
  - Register `SeedLoader` as an `IHostedService` in `RasaRoot.Api` startup so it runs once on application start
  - Create `RasaRoot.Tests` xUnit project; add FsCheck.Xunit NuGet package
  - [ ]* 2.1 Write property test for SeedLoader idempotence
    - **Property 1: SeedLoader idempotence**
    - Run `SeedLoader.LoadAsync()` twice against an in-memory or temp-file Relate session; assert node counts and relationship counts are identical after both runs
    - **Validates: Requirements 2.10, 2.11**
  - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.5, 2.6, 2.7, 2.8, 2.9, 2.10, 2.11_

- [x] 3. Checkpoint — seed data verified
  - Ensure all tests pass, ask the user if questions arise.
  - Verify by running: `dotnet test` (seed idempotence property passes) and `dotnet run --project src/RasaRoot.Api` → `GET /health` returns `{"relate":"1.6.0"}`

- [x] 4. Intent extraction service
  - Define shared `QueryConstraints` record in `RasaRoot.Data/Models/`
  - Implement `IntentService` in `RasaRoot.Api/Services/IntentService.cs`: calls Azure OpenAI GPT-4o via `Azure.AI.OpenAI` NuGet package using structured JSON output schema (json_schema response format) to return `QueryConstraints`; the system prompt describes the culinary domain and all 6 known regional variants
  - Handle the no-dish-family case: when `DishFamily` is null or empty after extraction, throw a typed exception that the controller maps to HTTP 400
  - Handle Azure OpenAI errors: catch `RequestFailedException` and map to HTTP 502
  - Implement `POST /api/query` stub in `QueryController`: calls `IntentService`, returns the `QueryConstraints` JSON (candidates list will be populated in later tasks)
  - [ ]* 4.1 Write property test for QueryConstraints structural completeness
    - **Property 8: QueryResponse structural completeness** (partial — constraint extraction only)
    - Generate random valid dish-family queries; mock Azure OpenAI to return a fixed constraint JSON; assert deserialized `QueryConstraints` has non-null `DishFamily`, non-null list fields, and no null `Avoid` entries
    - **Validates: Requirements 3.1, 3.4**
  - _Requirements: 3.1, 3.2, 3.3, 3.4, 3.5_

- [x] 5. Deterministic Cypher graph filter
  - Implement `GraphService.FindVariantsByConstraintsAsync()` in `RasaRoot.Api/Services/GraphService.cs`: returns an individual candidate for each MenuItem connected to a variant in the requested family; carries restaurant, description, and source data; ranks from listing-specific evidence and preserves regional contradictions
  - Verify positive and avoided claims from each linked EvidenceSource text. An explicit avoided claim is Contradicted even if there are no other positive clues.
  - Keep shared `CandidateResult`, `EvidencePath`, and query contracts in `RasaRoot.Data/Models/`
  - Wire `GraphService` into `QueryController.POST /api/query`; response now includes candidate list (without ClaimStatus or evidence yet)
  - [ ]* 5.1 Write property test for graph filter inclusion correctness
    - **Property 2: Graph filter inclusion correctness**
    - For random region values drawn from known Place names, assert each returned listing's RegionalVariant connects to that Place and mismatched origins are recorded as contradictions
    - **Validates: Requirements 4.1**
  - [ ]* 5.2 Write property test for graph filter exclusion correctness
    - **Property 3: Graph filter exclusion correctness**
    - For random Avoid lists drawn from known culinary attributes, assert listing-level evidence that supports an avoided claim yields Contradicted status; keep the candidate visible
    - **Validates: Requirements 4.2, 4.3, 4.4**
  - _Requirements: 4.1, 4.2, 4.3, 4.4, 4.5_

- [x] 6. Hybrid search with stable Relate SEARCH queries
  - Add embedding generation helper (extracted from SeedLoader) in `GraphService`: calls the configured embedding provider with the user's query text and checks for 1536 dimensions
  - Implement `GraphService.FindCandidatesByHybridSearchAsync()`: executes separate MenuItem vector, MenuItem full-text, and LocalAlias full-text SEARCH queries; fuses their ranks in C# with WRRF (weights 0.50, 0.35, 0.15; constant 60)
  - Implement `GraphService.MergeAndDeduplicate()`: merges deterministic and hybrid ranks by MenuItem identity using equal-weight WRRF; separate listings for the same variant remain distinct
  - Keep the hybrid search independent of preview flags; `COMBINE` is unsupported in the pinned v1.6.0 binary
  - Update `QueryController.POST /api/query` to call both filter and hybrid search, then merge
  - [ ]* 6.1 Write property test for embedding dimensionality
    - **Property 6: Embedding dimensionality**
    - Generate random non-empty strings; mock Azure OpenAI embedding call; assert returned float[] has exactly 1536 elements
    - **Validates: Requirements 5.2**
  - [ ]* 6.2 Write property test for merge deduplication
    - **Property 4: Merge deduplication**
    - Generate two CandidateResult lists with random overlap by MenuItem identity; assert each listing appears once and different listings of the same variant remain distinct
    - **Validates: Requirements 5.3**
  - [ ]* 6.3 Write property test for merge score monotonicity
    - **Property 5: Merge score monotonicity**
    - Generate overlapping CandidateResult lists with random rank orders; assert merged scores equal the documented equal-weight WRRF formula
    - **Validates: Requirements 5.4**
  - _Requirements: 5.1, 5.2, 5.3, 5.4, 5.5_

- [x] 7. Checkpoint — hybrid search verified
  - Ensure all tests pass, ask the user if questions arise.
  - Verify by posting `{"query":"thin salty Kerala banana chips not sweet"}` to `POST /api/query` and confirming `Kaya Varuthathu` appears first in the candidates list.

- [x] 8. ClaimStatus assignment, evidence path, and explanation
  - Implement `GraphService.BuildEvidencePathAsync()`: resolves a specific listing and its linked restaurant/evidence source; verifies and contradicts claims from that listing's evidence text; populates source name, URL, verification time, and illustrative flag when available
  - Implement `GraphService.AssignClaimStatus()` as a pure function over `(QueryConstraints, EvidencePath)` following the four exclusive rules: Match / PartialMatch / Contradicted / Unknown
  - Define `EvidencePath` and update `CandidateResult` and `QueryResponse` records in `RasaRoot.Api/Models/`
  - Implement `ExplanationService.GenerateExplanationAsync()`: sends structured evidence data to GPT-4o; system prompt instructs the model to name specific ingredients and preparation methods from the evidence and to list missing attributes explicitly rather than fabricating reasons
  - Update `QueryController.POST /api/query` to: build evidence paths for all candidates, assign ClaimStatus, generate explanation, return complete `QueryResponse`
  - [ ]* 8.1 Write property test for ClaimStatus correctness
    - **Property 7: ClaimStatus correctness**
    - Generate random (VerifiedAttributes, MissingAttributes, ContradictedAttributes) combinations; assert the four exclusive ClaimStatus assignment rules hold for all combinations
    - **Validates: Requirements 6.1, 6.2, 6.3, 6.4, 6.5**
  - [ ]* 8.2 Write property test for EvidencePath minimum depth
    - **Property 9: EvidencePath minimum depth for matched variants**
    - For CandidateResults with Status=Match or PartialMatch, assert the hop count (VerifiedAttributes + MenuItemName + EvidenceText) is >= 5
    - **Validates: Requirements 7.1, 7.2**
  - [ ]* 8.3 Write property test for QueryResponse structural completeness
    - **Property 8: QueryResponse structural completeness**
    - Generate random QueryResponse objects; serialize to JSON and deserialize; assert Constraints, Candidates, and Explanation are all non-null
    - **Validates: Requirements 7.6**
  - _Requirements: 6.1, 6.2, 6.3, 6.4, 6.5, 7.1, 7.2, 7.3, 7.4, 7.5, 7.6_

- [x] 9. Blazor UI implementation
  - Implement `RasaRoot.Web` Blazor Server project with an `HttpClient` registered to point at `RasaRoot.Api`
  - Implement `Chat.razor`: text input field, submit button, scrollable message history showing the user's query and the agent's natural-language explanation
  - Implement `VariantCard.razor`: receives a menu-listing `CandidateResult`; displays listing name, variant, restaurant, relevance score, and ClaimStatus badge colour-coded by CSS class
  - Implement `EvidencePathView.razor`: receives an `EvidencePath`; shows listing description, restaurant, source text, and provenance (including an illustrative-data label) in the expandable trace
  - Ask a focused style question when a request contains only a supported dish family with no distinguishing clue and no candidate Match
  - Wire the query pipeline: submit in `Chat.razor` → stream progress from `POST /api/query/stream` → render `VariantCard` list and a live Graph Trace tab; retain `POST /api/query` for request-response clients
  - Verify all 4 demo query scenes:
    1. "Show me banana chips" → individual listings plus a question about which regional style
    2. "The thin salty Kerala kind with coconut-oil aroma—not the sweet one" → Kaya Varuthathu listings=Match, sweet Sharkkara Varatti listings=Contradicted
    3. "Actually I want the sweet festive one" → sweet Sharkkara Varatti listings=Match with updated explanation
    4. "I want Bengaluru-style biryani with short-grain rice" → Donne Biryani=Match, Hyderabadi Biryani=Contradicted
  - _Requirements: 8.1, 8.2, 8.3, 8.4, 8.5, 8.6, 8.7, 8.8, 8.9_

- [x] 10. Final checkpoint — build, tests, API scenes, and browser flow verified
  - Ensure all tests pass, ask the user if questions arise.

- [ ] 11. Demo polish and hackathon submission (docs/setup implemented; submission actions remain)
  - Verify `data/rasaroot.rl` is populated and committed to the repository (judges must be able to run without re-seeding)
  - Write `README.md` using the hackathon template: mode = single file, why Relate was chosen (evidence-backed culinary identity graph), setup steps (clone → restore → dotnet run), where data lives (`data/rasaroot.rl`)
  - Write final `AGENTS.md` with the complete standard Relate setup block including clone command, FFI extraction, ProjectReference, and required environment variables
  - Ensure `.env.example` is committed and `.env` is in `.gitignore`
  - Add GitHub topics `relate` and `relate-neo4j-hackathon` (document in README as a manual step)
  - Verify by doing a fresh clone into a temp directory and following the README steps — `GET /health` must return `{"relate":"1.6.0"}` and all 4 demo scenes must work
  - _Requirements: 9.1, 9.2, 9.3, 9.4, 9.5, 9.6_

## Notes

- Tasks marked with `*` are optional and can be skipped for a faster MVP
- Each task references specific requirements for traceability
- Checkpoints (Tasks 3, 7, 10) ensure incremental validation at key milestones
- Property tests use FsCheck (`FsCheck.Xunit`) with a minimum of 100 iterations per property
- All Azure OpenAI calls should be abstracted behind interfaces so property tests can mock them without real API calls
- `data/rasaroot.rl` must be committed; the seed loader is a convenience for local development but judges rely on the committed store
- The Relate.Net library is NOT on NuGet — the `relate` and `relate-ffi` directories must exist in the repo root

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1"] },
    { "id": 1, "tasks": ["2.1"] },
    { "id": 2, "tasks": ["3"] },
    { "id": 3, "tasks": ["4.1"] },
    { "id": 4, "tasks": ["5.1", "5.2"] },
    { "id": 5, "tasks": ["6.1", "6.2", "6.3"] },
    { "id": 6, "tasks": ["7"] },
    { "id": 7, "tasks": ["8.1", "8.2", "8.3"] },
    { "id": 8, "tasks": ["9"] },
    { "id": 9, "tasks": ["10"] },
    { "id": 10, "tasks": ["11"] }
  ]
}
```
