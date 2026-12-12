# RasaRoot

**Find the version of a dish you mean, with the evidence path to back it up.** RasaRoot resolves broad dish names such as “banana chips” into regional identities such as Kaya Varuthathu or Sharkkara Varatti. It combines structured intent extraction, Relate graph relationships, vector and full-text retrieval, and evidence-backed explanations.

## Use case

People often remember how a dish tastes or where they encountered it, but not its regional name. RasaRoot resolves broad dish requests such as “banana chips” into regional styles such as Kaya Varuthathu and Sharkkara Varatti. It shows each menu listing, restaurant, and evidence text so a user can see why the listing matches or conflicts with their preferences.

## How it uses Relate

- **Dependency:** [Relate](https://github.com/relatedb/relate) (`relatedb/relate`), the embedded graph database used by RasaRoot. The setup script fetches Relate v1.6.0; this submission contains the RasaRoot application and its graph store.
- **Mode:** Single-file embedded store.
- **Why this mode:** Relate runs inside the API process with no graph server to deploy. The persistent file is easy to inspect and reuse.
- **What the graph models:** `DishFamily → RegionalVariant → MenuItem → Restaurant` and `MenuItem → EvidenceSource`; variants also connect to origin places, ingredient, texture, flavor, preparation, and local-alias nodes. Queries use those relationships to ground the listing-level evidence checks.

## Why Relate

Regional food identity depends on connected context: a variant's place, ingredients, preparation, flavor, texture, aliases, and menu evidence. RasaRoot stores these relationships in a single embedded Relate graph so a similar-sounding result is not enough to claim a match. Each result represents one menu listing and exposes its regional style, restaurant, linked evidence text, and evidence status. Unsupported attributes are shown as missing. Seed menu and restaurant entries are illustrative demo data, not externally verified listings.

The API orchestrates a fixed workflow (intent extraction → graph and hybrid search → evidence checks → explanation) and makes bounded Azure OpenAI calls. It does not currently use a Microsoft Foundry Agent Service resource or autonomous agent runtime.

## Requirements

- Windows x64 for the included setup script and Relate v1.6.0 native library
- .NET 8 SDK
- Git
- Azure OpenAI credentials are optional; without them, local deterministic intent and embedding fallbacks keep the demo runnable

## Setup and run

From the repository root, prepare the Relate.Net source and native library:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\setup.ps1
$env:RelateNativeLibraryPath = (Resolve-Path .\relate-ffi\relate_ffi.dll).Path
Copy-Item .env.example .env
dotnet restore RasaRoot.slnx
```

To use your Foundry deployments, fill in `.env` with the Azure OpenAI resource endpoint, its API key, and the exact chat and embedding deployment names shown in Foundry. The endpoint should look like `https://<resource>.openai.azure.com`; the deployment names may differ from the model names. This app currently uses `AzureOpenAIClient` with API-key authentication. If endpoint or key is blank, RasaRoot uses the local deterministic intent and embedding fallback. Existing process environment variables take precedence over `.env`. Keep `.env` local; it is git-ignored.

Run the API and UI in separate terminals:

```powershell
dotnet run --project src/RasaRoot.Api
```

```powershell
dotnet run --project src/RasaRoot.Web
```

Open the UI at <http://localhost:5204>. The API listens at <http://localhost:5001>; health is available at <http://localhost:5001/health>. On its first run, the API seeds the graph and creates the indexes.

## Demo scenes

Use the prompt chips in the UI in order to see multi-turn context and evidence:

1. **“Show me banana chips”** — broad request returns the linked menu listings and asks which regional style you mean.
2. **“The thin salty Kerala kind with coconut-oil aroma—not the sweet one”** — matching Kaya Varuthathu listings are Match; sweet Sharkkara Varatti listings are Contradicted by their linked evidence.
3. **“Actually I want the sweet festive one”** — uses the prior dish family and matches the sweet Sharkkara Varatti listings.
4. **“I want Bengaluru-style biryani with short-grain rice”** — Donne Biryani is Match; Hyderabadi Biryani is Contradicted because its evidence identifies basmati rice.

The **Graph Trace** tab opens while a query is running. It receives progress events from the API and animates the extracted clues, candidate menu listings, claim statuses, and evidence paths as each stage completes. The Conversation tab remains available for the final explanations and listing cards.

## Data and search

## Where the data lives

The persistent single-file graph store is `data/rasaroot.rl`. The curated seed is `src/RasaRoot.Data/seed.cypher`; the API loads it idempotently on startup, labels seed evidence as illustrative when it has no source URL, and refreshes embeddings when their source changes. The store contains 2 dish families, 6 regional variants, 21 menu items, 6 restaurants, and one linked evidence record per menu item.

Search uses `menuitem_embedding`, `menuitem_fulltext`, and `localalias_fulltext` to find listings by description, name, and local name. C# combines those search ranks, then fuses the hybrid results with the graph/evidence ranking using weighted reciprocal rank (constant 60). Variant vector and full-text indexes are also retained. Relate v1.6.0 does not accept `RELATE_PREVIEW=hybrid-search`, so that preview is not required.

`POST /api/query/stream` emits flushed server-sent events for intent extraction, relationship lookup, vector and full-text retrieval, each completed evidence path, and the final explanation. These are RasaRoot pipeline events and discovered graph paths, not low-level per-node engine telemetry. The existing `POST /api/query` endpoint remains available for request-response clients.

## Verification

```powershell
$env:RelateNativeLibraryPath = (Resolve-Path .\relate-ffi\relate_ffi.dll).Path
dotnet build RasaRoot.slnx
dotnet test RasaRoot.slnx
```

The code and seed data are in this repository. The Relate source and native build artifacts are installed by `scripts/setup.ps1` instead of being duplicated in Git. Add the GitHub topics `relate` and `relate-neo4j-hackathon` in the repository settings before submission.
