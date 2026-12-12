# Requirements Document

## Introduction

RasaRoot is a food-identity application that resolves a generic dish name (e.g., "banana chips") into a regional variant through individual menu listings, using a Relate graph database as the connected context store. The API orchestrates intent extraction, graph and hybrid search, evidence checks, and an explanation; Azure OpenAI is used for bounded model calls. This project does not use an autonomous Microsoft Foundry Agent Service runtime. It targets the Relate by Neo4j Hackathon and demonstrates how connected graph context improves results over semantic similarity alone.

**Tagline:** *Don't search for a dish. Find the version you remember.*

## Glossary

- **RasaRoot Pipeline**: The API's fixed workflow that processes a query end-to-end. It is not a Microsoft Foundry Agent Service resource or autonomous agent runtime.
- **API**: The ASP.NET Core Web API backend (`RasaRoot.Api`).
- **Blazor_UI**: The Blazor Server frontend (`RasaRoot.Web`).
- **ClaimStatus**: A four-value classification (Match, Partial Match, Contradicted, Unknown) indicating how well a menu item's evidence supports the user's request.
- **DishFamily**: A broad dish category node in the graph (e.g., Banana Chips, Biryani).
- **EvidencePath**: The graph path from DishFamily and RegionalVariant to one MenuItem, its Restaurant, and linked EvidenceSource, with listing-level verified, missing, and contradicted claims.
- **EvidenceSource**: A node holding text, optional source name/URL/verification time, and an optional illustrative flag. Unattributed seed records are demo evidence and are not described as externally verified.
- **ExplanationService**: The service that calls GPT-4o to produce a natural-language explanation from a structured EvidencePath.
- **FlavorProfile**: A node representing a taste characteristic (e.g., salty, sweet, pepper-forward).
- **GraphService**: The service that executes Cypher queries and hybrid searches against the Relate store.
- **Hybrid_Search**: Separate Relate MenuItem vector, MenuItem full-text, and LocalAlias full-text `SEARCH` queries fused in C# with weighted reciprocal rank (WRRF); this works with the stable v1.6.0 surface and does not use `COMBINE` or a preview flag.
- **Ingredient**: A node representing a food ingredient used in a RegionalVariant.
- **IntentService**: The service that calls GPT-4o to parse a natural-language query into structured QueryConstraints.
- **LocalAlias**: A node holding an alternate name or transliteration for a RegionalVariant.
- **MenuItem**: A graph listing record connected to a RegionalVariant, Restaurant, and EvidenceSource. Seed listing text is labelled illustrative until external provenance is added.
- **Place**: A node representing a geographic origin (e.g., Kerala, Ambur, Bengaluru).
- **PreparationMethod**: A node representing a cooking technique (e.g., thin-sliced frying, dum cooking).
- **QueryConstraints**: A structured model capturing dish family, region, textures, flavors, ingredients, and an avoid list extracted from a natural-language query.
- **QueryResponse**: The API response model aggregating ranked listing candidates, each with ClaimStatus, score, and EvidencePath, plus an optional clarification question.
- **Relate_Store**: The embedded single-file `.rl` database at `data/rasaroot.rl` powered by Relate.Net.
- **RegionalVariant**: A specific regional identity of a dish (e.g., Kaya Varuthathu, Ambur Biryani).
- **Restaurant**: A node representing the establishment offering a MenuItem.
- **SeedLoader**: The startup component that idempotently loads the curated dataset and creates indexes in the Relate_Store.
- **Texture**: A node representing a physical texture characteristic (e.g., thin, crisp, sticky-crunchy).
- **VariantCard**: The Blazor UI component that displays one menu listing with its variant, restaurant, ClaimStatus colour-coding, and score badge.

## Requirements

### Requirement 1: Repo Scaffold and Relate Toolchain

**User Story:** As a developer, I want a fully configured .NET 8 solution with Relate.Net wired in, so that I can build and run the project from a fresh clone without manual setup steps.

#### Acceptance Criteria

1. THE API SHALL expose a `GET /health` endpoint that returns the Relate engine version as a JSON object.
2. WHEN a developer clones the repository and follows the README setup steps, THE API SHALL start without errors.
3. THE Solution SHALL contain projects `RasaRoot.Api`, `RasaRoot.Web`, and `RasaRoot.Data` referencing the Relate.Net project via a local `ProjectReference`.
4. THE Solution SHALL include a `.env.example` file with placeholder keys `AZURE_OPENAI_ENDPOINT`, `AZURE_OPENAI_API_KEY`, `AZURE_OPENAI_DEPLOYMENT_NAME`, `RELATE_PREVIEW`, and `RelateNativeLibraryPath`.
5. THE Solution SHALL include a `dotnet new gitignore`-generated `.gitignore` at the solution root.
6. THE Solution SHALL include an `AGENTS.md` file describing the standard Relate toolchain setup block for coding agents.
7. THE API SHALL log that Hybrid_Search uses the stable v1.6.0 search surface; it SHALL NOT require or set the unsupported `hybrid-search` preview flag.

### Requirement 2: Graph Schema and Curated Seed Data

**User Story:** As the system, I want a fully populated Relate graph with culinary provenance data for two dish families and six regional variants, so that the Agent can reason over verified relationships.

#### Acceptance Criteria

1. THE Relate_Store SHALL contain exactly the node types: `DishFamily`, `RegionalVariant`, `Place`, `Ingredient`, `PreparationMethod`, `Texture`, `FlavorProfile`, `LocalAlias`, `MenuItem`, `Restaurant`, and `EvidenceSource`.
2. THE Relate_Store SHALL contain the relationships `HAS_VARIANT`, `ORIGINATES_IN`, `KNOWN_AS`, `USES`, `PREPARED_BY`, `HAS_TEXTURE`, `HAS_FLAVOR`, `CLAIMS_STYLE`, `OFFERED_BY`, and `SUPPORTED_BY` as defined in the graph schema.
3. THE Relate_Store SHALL contain exactly 2 `DishFamily` nodes: `Banana Chips` and `Biryani`.
4. THE Relate_Store SHALL contain exactly 6 `RegionalVariant` nodes: `Kaya Varuthathu`, `Sharkkara Varatti`, `Ambur Biryani`, `Donne Biryani`, `Hyderabadi Biryani`, and `Dindigul Biryani`.
5. THE Relate_Store SHALL contain between 20 and 30 `MenuItem` nodes, each connected to a `RegionalVariant`, a `Restaurant`, and at least one `EvidenceSource` node via the corresponding relationships.
6. WHEN an `EvidenceSource` has no source URL or verification metadata, THE SeedLoader SHALL label it as illustrative demo data; the UI SHALL not present that seed text as externally verified.
7. EACH `RegionalVariant` and `MenuItem` node SHALL have a `descriptionEmbedding` property of type `float32` array with 1536 dimensions generated by the configured embedding provider.
8. THE Relate_Store SHALL have VECTOR indexes named `variant_embedding` on `RegionalVariant.descriptionEmbedding` and `menuitem_embedding` on `MenuItem.descriptionEmbedding`.
9. THE Relate_Store SHALL have FULLTEXT indexes named `variant_fulltext` and `menuitem_fulltext` on each entity's name and description, and `localalias_fulltext` on `LocalAlias.alias`, using the standard-folding analyzer.
10. WHEN the SeedLoader runs at startup, THE SeedLoader SHALL create all nodes, relationships, and indexes idempotently so that repeated restarts do not create duplicate data.
11. WHEN seed data already exists in the Relate_Store, THE SeedLoader SHALL complete without errors or duplicate nodes.

### Requirement 3: Intent Extraction

**User Story:** As a user, I want the Agent to understand my natural-language food query, so that it can find the dish variant I actually mean without requiring me to know technical terms.

#### Acceptance Criteria

1. WHEN a user submits a natural-language query to `POST /api/query`, THE IntentService SHALL extract a `QueryConstraints` object containing: dish family, region, textures, flavors, ingredients, and an avoid list.
2. WHEN a query contains contradictory constraints (e.g., both "salty" and "not salty"), THE IntentService SHALL include the conflicting terms in the avoid list rather than silently dropping them.
3. WHEN a query contains no recognizable dish family, THE API SHALL return an HTTP 400 response with a descriptive error message.
4. THE IntentService SHALL call Azure OpenAI GPT-4o with a structured JSON output schema so that the response is always machine-parseable.
5. WHEN the Azure OpenAI service returns an error, THE IntentService SHALL surface the error to the caller with an HTTP 502 response and a descriptive message.

### Requirement 4: Deterministic Cypher Graph Filter

**User Story:** As the system, I want to find individual menu listings connected to regional variants and verify each listing against its own linked evidence, so that results reflect the restaurant/menu evidence rather than attributes copied from a representative variant.

#### Acceptance Criteria

1. THE GraphService SHALL return one candidate per `MenuItem` connected to a `RegionalVariant` in the requested family, retaining menu item name, restaurant, description, and linked source metadata.
2. WHEN QueryConstraints include a region, THE GraphService SHALL inspect the linked variant's `ORIGINATES_IN` relationship; a different origin is recorded as a contradiction for that listing.
3. WHEN QueryConstraints include requested attributes, THE GraphService SHALL verify each attribute from that listing's linked `EvidenceSource.text`; unsupported requested attributes are recorded as missing.
4. WHEN a listing's linked evidence directly supports an avoided attribute, THE GraphService SHALL record a contradiction even if no positive attribute was requested.
5. WHEN the graph contains no menu listings for the requested family, THE GraphService SHALL return an empty list rather than an error, allowing the search stage to proceed independently.

### Requirement 5: Hybrid Search

**User Story:** As the system, I want to broaden candidate recall using combined vector and full-text search, so that spelling variations, aliases, and semantically similar descriptions are captured.

#### Acceptance Criteria

1. THE GraphService SHALL search `MenuItem` descriptions/names with separate `menuitem_embedding` and `menuitem_fulltext` queries, and search local names with `localalias_fulltext`; C# SHALL combine their ranks using WRRF weights 0.50, 0.35, and 0.15 (constant 60).
2. WHEN Azure OpenAI is configured, THE GraphService SHALL generate a 1536-dimensional query embedding before vector search; otherwise it SHALL use the deterministic local 1536-dimensional embedder.
3. THE GraphService SHALL merge hybrid search results with deterministic graph/evidence ordering and deduplicate by `MenuItem` node identity, keeping separate listings of the same variant distinct.
4. THE GraphService SHALL fuse the deterministic and hybrid rank orders using equal-weight WRRF (constant 60).
5. Hybrid search SHALL run without `RELATE_PREVIEW=hybrid-search`; the v1.6.0 binary rejects that unsupported preview flag.

### Requirement 6: ClaimStatus Assignment

**User Story:** As a user, I want each candidate result to show how well the evidence supports my request, so that I can trust the recommendation without taking it on faith.

#### Acceptance Criteria

1. WHEN all requested attributes for a menu listing are verified by its linked `EvidenceSource` nodes, THE Agent SHALL assign `ClaimStatus = Match`.
2. WHEN some but not all requested attributes are verified by evidence, THE Agent SHALL assign `ClaimStatus = Partial Match`.
3. WHEN an `EvidenceSource` node explicitly contradicts a requested attribute (e.g., evidence states "jaggery-coated" but user requested "not sweet"), THE Agent SHALL assign `ClaimStatus = Contradicted`.
4. WHEN no linked `EvidenceSource` nodes support any requested attributes for a menu listing, THE Agent SHALL assign `ClaimStatus = Unknown`.
5. THE Agent SHALL never assign `ClaimStatus = Match` to a menu listing that has no connected `EvidenceSource` nodes.

### Requirement 7: Evidence Path and Natural-Language Explanation

**User Story:** As a user, I want to see the evidence path behind each result and a plain-English explanation, so that I can verify why the Agent matched or rejected a variant.

#### Acceptance Criteria

1. THE GraphService SHALL build an `EvidencePath` from `DishFamily` through `RegionalVariant` to a specific `MenuItem`, its `Restaurant`, and its linked `EvidenceSource`, including source name, URL, verification time, and illustrative-data status when available.
2. WHEN a `RegionalVariant` has a `ClaimStatus` of `Match` or `Partial Match`, THE EvidencePath SHALL contain at least 5 hops.
3. THE ExplanationService SHALL call GPT-4o with the structured `EvidencePath` and `QueryConstraints` and return a natural-language explanation that names specific ingredients, preparation methods, and the evidence source text.
4. WHEN the `ExplanationService` generates an explanation for a `Kaya Varuthathu` match, THE explanation SHALL mention "raw banana" and "coconut oil".
5. WHEN the evidence for a variant is insufficient, THE ExplanationService SHALL return an explanation that explicitly states the missing attributes rather than fabricating a reason.
6. THE QueryResponse SHALL aggregate: ranked candidate list (each with variant name, ClaimStatus, score, EvidencePath), the natural-language explanation, and the extracted QueryConstraints.
7. WHEN a request names only a dish family, has no distinguishing clues, and no candidate is a Match, THE API SHALL return a focused style clarification in `ClarificationQuestion`.

### Requirement 8: Blazor UI

**User Story:** As a user, I want a web interface with a chat panel, variant cards, and evidence paths, so that I can interact with the Agent conversationally and inspect the reasoning behind each result.

#### Acceptance Criteria

1. THE Blazor_UI SHALL display a `Chat.razor` component with a text input field and a scrollable message history.
2. WHEN a user submits a query, THE Blazor_UI SHALL stream progress from `POST /api/query/stream` and display the response without a full page reload; `POST /api/query` remains available to request-response clients.
3. THE Blazor_UI SHALL display a card for each menu listing showing the menu item name, regional variant, restaurant, ClaimStatus badge (colour-coded green/amber/red/grey), and relevance score.
4. THE Blazor_UI SHALL display an expandable evidence path per listing with DishFamily → RegionalVariant → MenuItem → Restaurant/EvidenceSource and any verified, missing, or contradicted claims.
5. WHEN a source is marked illustrative, THE Blazor_UI SHALL identify it as demo data that has not been externally verified.
6. WHEN ClaimStatus is `Match`, THE listing card SHALL display a green badge.
7. WHEN ClaimStatus is `Partial Match`, THE listing card SHALL display an amber badge.
8. WHEN ClaimStatus is `Contradicted`, THE listing card SHALL display a red border.
9. WHEN ClaimStatus is `Unknown`, THE listing card SHALL display a grey badge.
10. THE Blazor_UI SHALL support all 4 demo scenes: a generic query with a style question, constrained Kerala banana chips with listing-level matches and contradictions, preference switch, and Bengaluru biryani query.

### Requirement 9: Hackathon Submission Readiness

**User Story:** As a hackathon participant, I want the repository to meet all submission requirements, so that judges can evaluate the project without setup failures.

#### Acceptance Criteria

1. THE Repository SHALL contain `data/rasaroot.rl` committed as a persistent Relate_Store that judges can use without running the seed loader.
2. THE Repository SHALL contain a `README.md` using the hackathon template that describes: mode (single file), why Relate was chosen, setup steps, and where data lives.
3. THE Repository README SHALL include step-by-step setup instructions that work from a fresh clone on Windows.
4. THE Repository SHALL be tagged with GitHub topics `relate` and `relate-neo4j-hackathon`.
5. WHEN a judge follows the README setup steps on a fresh clone, THE API SHALL start and return a valid response to `GET /health`.
6. THE Repository SHALL include a `AGENTS.md` file with the standard Relate toolchain setup block so that coding agents can replicate the environment.
