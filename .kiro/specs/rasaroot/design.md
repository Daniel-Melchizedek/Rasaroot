# Design Document: RasaRoot

## Overview

RasaRoot is a food-identity resolution application built on a Relate graph database. Its API orchestrates a fixed pipeline and makes bounded Azure OpenAI calls for intent extraction, embeddings, and explanation. It does not use a Microsoft Foundry Agent Service resource or autonomous agent runtime. Each result is a concrete menu listing with its regional variant, restaurant, and linked evidence.

The system targets the Relate by Neo4j Hackathon. Its key claim is that **connected graph context makes food identity results more reliable**: instead of returning a similarity score alone, each recommendation exposes the evidence path from dish family through regional variant to a specific menu listing, restaurant, and source text. Seed listings without external provenance are explicitly labelled illustrative demo data.

The stack is ASP.NET Core Web API (.NET 8) + Blazor Server + Relate.Net (embedded single-file `.rl` store) + Azure OpenAI GPT-4o.

---

## Architecture

```
┌─────────────────────────────────────┐
│          Blazor Server UI           │
│  Chat.razor  ListingCard.razor      │
│  EvidencePathView + GraphTrace      │
└────────────────┬────────────────────┘
                 │  HTTP (HttpClient)
                 ▼
┌─────────────────────────────────────┐
│       ASP.NET Core Web API          │
│  POST /api/query                    │
│  POST /api/query/stream             │
│  GET  /health                       │
│                                     │
│  ┌────────────┐  ┌───────────────┐  │
│  │IntentService│  │GraphService   │  │
│  │(GPT-4o)    │  │(Relate.Net)   │  │
│  └────────────┘  └───────┬───────┘  │
│  ┌────────────────────────▼───────┐  │
│  │      ExplanationService        │  │
│  │      (GPT-4o)                  │  │
│  └────────────────────────────────┘  │
└───────────────────┬─────────────────┘
                    │  Relate.Net (native FFI)
                    ▼
┌─────────────────────────────────────┐
│       Relate Store (rasaroot.rl)    │
│  VECTOR INDEX variant_embedding     │
│  FULLTEXT INDEX variant_fulltext    │
│  FULLTEXT INDEX menuitem_fulltext   │
│  VECTOR INDEX menuitem_embedding    │
│  FULLTEXT INDEX localalias_fulltext │
└─────────────────────────────────────┘
                    │
         ┌──────────┴──────────┐
         ▼                     ▼
┌─────────────────┐   ┌────────────────┐
│  Azure OpenAI   │   │  Azure OpenAI  │
│  GPT-4o         │   │  Embeddings    │
│  (intent +      │   │  text-embed-   │
│   explanation)  │   │  ding-3-small  │
└─────────────────┘   └────────────────┘
```

**Request flow:**

1. User sends natural-language text via `Chat.razor`.
2. Blazor POSTs to `POST /api/query/stream` and consumes server-sent progress events; `POST /api/query` remains available to non-streaming clients.
3. `IntentService` calls GPT-4o → returns `QueryConstraints`.
4. `GraphService.FindVariantsByConstraintsAsync()` loads each menu listing connected to the dish family and ranks it using that listing's linked evidence.
5. `GraphService.FindCandidatesByHybridSearchAsync()` runs separate menu-item vector, menu-item full-text, and local-alias SEARCH queries and fuses their ranks in C#.
6. The graph/evidence and hybrid rank orders are fused; menu listings remain separate even when they share a regional variant.
7. `GraphService.BuildEvidencePathAsync()` resolves the listing-specific restaurant and evidence metadata and assigns ClaimStatus from explicit source claims.
8. `ExplanationService` calls GPT-4o → returns natural-language explanation.
9. A style-only family request with no Match adds a focused `ClarificationQuestion` to `QueryResponse`.
10. `QueryResponse` returned to Blazor and rendered.

---

## Components and Interfaces

### RasaRoot.Api

**QueryController** (`Controllers/QueryController.cs`)
- `POST /api/query` — accepts `{ "query": "..." }`, returns `QueryResponse`
- `POST /api/query/stream` — accepts the same request and streams pipeline progress as server-sent events
- `GET /health` — returns `{ "relate": "<version>" }`

**IntentService** (`Services/IntentService.cs`)
```csharp
Task<QueryConstraints> ExtractConstraintsAsync(string naturalLanguageQuery);
```
Calls Azure OpenAI GPT-4o with a structured JSON output schema. The system prompt describes the culinary domain and the six known dish families and regional variants. The response schema enforces a JSON object with fields: `dishFamily`, `region`, `textures[]`, `flavors[]`, `ingredients[]`, `avoid[]`.

**GraphService** (`Services/GraphService.cs`)
```csharp
Task<List<CandidateResult>> FindVariantsByConstraintsAsync(QueryConstraints constraints);
Task<List<CandidateResult>> FindCandidatesByHybridSearchAsync(QueryConstraints constraints, string queryText);
List<CandidateResult> MergeAndDeduplicate(List<CandidateResult> deterministic, List<CandidateResult> hybrid);
Task<EvidencePath> BuildEvidencePathAsync(QueryConstraints constraints, string variantName, string? menuItemName);
ClaimStatus AssignClaimStatus(EvidencePath path);
```

`FindCandidatesByHybridSearchAsync` uses the stable index-backed queries below. It searches MenuItem vector and full-text indexes (weights 0.50 and 0.35) and the LocalAlias full-text index (weight 0.15), then fuses their ranks with constant 60. The final merge fuses the deterministic graph/evidence ordering and hybrid ordering with equal weights. Candidate identity is the menu item name, not the regional variant name.

```cypher
MATCH (m:MenuItem)
SEARCH m IN (VECTOR INDEX menuitem_embedding FOR $queryVector LIMIT 20)
SCORE AS score
RETURN m.name AS menuItem, score ORDER BY score DESC;

MATCH (m:MenuItem)
SEARCH m IN (FULLTEXT INDEX menuitem_fulltext FOR $queryText LIMIT 20)
SCORE AS score
RETURN m.name AS menuItem, score ORDER BY score DESC;

MATCH (a:LocalAlias)
SEARCH a IN (FULLTEXT INDEX localalias_fulltext FOR $queryText LIMIT 20)
SCORE AS score
RETURN a.alias AS alias, score ORDER BY score DESC;
```

> **Note:** Relate v1.6.0 rejects `RELATE_PREVIEW=hybrid-search` and does not support the `COMBINE` source. Do not set that preview flag. The separate vector and full-text queries are fused in C#.

**ExplanationService** (`Services/ExplanationService.cs`)
```csharp
Task<string> GenerateExplanationAsync(QueryConstraints constraints, List<CandidateResult> candidates);
```
Calls GPT-4o with the structured evidence data. The prompt instructs the model to name specific ingredients and preparation methods from the evidence and to state missing attributes explicitly when evidence is insufficient.

### RasaRoot.Data

**SeedLoader** (`SeedLoader.cs`)
```csharp
Task LoadAsync(IRelateSession session);
```
Reads `seed.cypher`, executes in a transaction, creates indexes using `CREATE INDEX IF NOT EXISTS`. Called once at API startup via `IHostedService`.

`seed.cypher` — Contains all `MERGE` statements for nodes, relationships, and index creation for the full 6-variant, 20–30 menu-item dataset.

### RasaRoot.Web

**Chat.razor** — Text input + scrollable message history. Each submission streams progress from `POST /api/query/stream`; the API's request-response endpoint remains available.

**VariantCard.razor** — Receives one menu-listing `CandidateResult`. Displays menu item name, variant, restaurant, ClaimStatus badge, score, and expandable evidence path.

**EvidencePathView.razor** — Receives an `EvidencePath`. Renders the family, variant, verified claims, listing, restaurant, source text, and provenance. Illustrative seed sources are clearly labelled.

**GraphTrace.razor** — Shows each menu listing as a separate animated lane while streaming. A selectable inspector exposes restaurant and source metadata. Generic dish-family requests display a focused style question.

---

## Data Models

### QueryConstraints
```csharp
record QueryConstraints(
    string DishFamily,
    string? Region,
    List<string> Textures,
    List<string> Flavors,
    List<string> Ingredients,
    List<string> Avoid
);
```

### CandidateResult
```csharp
record CandidateResult(
    string VariantName,              // repeated for listings of the same regional variant
    ClaimStatus Status,
    double Score,
    EvidencePath Path                // Path.MenuItemName is the candidate identity
);
```

### ClaimStatus
```csharp
enum ClaimStatus { Match, PartialMatch, Contradicted, Unknown }
```

`AssignClaimStatus()` currently receives the completed `EvidencePath`; contradictions take precedence, then complete/partial positive support, otherwise Unknown.

### EvidencePath
```csharp
record EvidencePath(
    string DishFamily,
    string RegionalVariant,
    List<string> VerifiedAttributes,   // ingredient, texture, flavor, method nodes
    List<string> MissingAttributes,    // requested but not evidenced
    List<string> ContradictedAttributes,
    string? MenuItemName,
    string? EvidenceText,
    string? MenuItemDescription,
    string? RestaurantName,
    EvidenceSourceDetails? Source
);
```

`EvidenceSourceDetails` contains source name, URL, verification time, and `IsIllustrative`.

### QueryResponse
```csharp
record QueryResponse(
    QueryConstraints Constraints,
    List<CandidateResult> Candidates,
    string Explanation,
    string? ClarificationQuestion
);
```

### Graph Node Properties

| Node Type | Required Properties |
|---|---|
| `DishFamily` | `name: string` |
| `RegionalVariant` | `name: string`, `description: string`, `descriptionEmbedding: float32[1536]` |
| `Place` | `name: string`, `region: string` |
| `Ingredient` | `name: string` |
| `PreparationMethod` | `name: string` |
| `Texture` | `name: string` |
| `FlavorProfile` | `name: string` |
| `LocalAlias` | `alias: string`, `language: string?` |
| `MenuItem` | `name: string`, `description: string`, `descriptionEmbedding: float32[1536]` |
| `Restaurant` | `name: string` |
| `EvidenceSource` | `text: string`, `sourceName: string?`, `sourceUrl: string?`, `verifiedAt: string?`, `isIllustrative: bool?` |

---

## Correctness Properties

*A property is a characteristic or behavior that should hold true across all valid executions of a system — essentially, a formal statement about what the system should do. Properties serve as the bridge between human-readable specifications and machine-verifiable correctness guarantees.*

### Property 1: SeedLoader idempotence

*For any* valid Relate store, running `SeedLoader.LoadAsync()` twice in sequence SHALL produce the same node count, relationship count, and index set as running it once.

**Validates: Requirements 2.10, 2.11**

### Property 2: Listing graph inclusion correctness

*For any* supported dish family, every candidate returned by `FindVariantsByConstraintsAsync()` SHALL identify one `MenuItem` connected to a `RegionalVariant` in that family. Each listing identity SHALL appear once.

**Validates: Requirements 4.1**

### Property 3: Listing evidence and avoid correctness

*For any* listing whose linked evidence text explicitly supports an avoided attribute, its completed `EvidencePath` SHALL record a contradiction and its status SHALL be `Contradicted`, even when no positive attribute is requested. Listings are retained for explaining conflicts.

**Validates: Requirements 4.3, 4.4 and 6.3**

### Property 4: Merge deduplication

*For any* two lists of `CandidateResult` items (deterministic and hybrid) that share one or more menu item names, `MergeAndDeduplicate()` SHALL return a list where each menu item listing appears exactly once and different listings of the same variant remain distinct.

**Validates: Requirements 5.3**

### Property 5: Merge score monotonicity

*For any* candidate that appears in both deterministic and hybrid input lists, its merged score SHALL be computed from its position in each ordered result list using equal-weight WRRF with constant 60.

**Validates: Requirements 5.4**

### Property 6: Embedding dimensionality

*For any* non-empty string input to the embedding generation function, the returned `float[]` array SHALL have exactly 1536 elements.

**Validates: Requirements 5.2**

### Property 7: ClaimStatus correctness

*For any* `EvidencePath`, `AssignClaimStatus()` SHALL satisfy:
- Returns `Match` if and only if `MissingAttributes` is empty AND `ContradictedAttributes` is empty AND `VerifiedAttributes` is non-empty.
- Returns `PartialMatch` if and only if `VerifiedAttributes` is non-empty AND `MissingAttributes` is non-empty AND `ContradictedAttributes` is empty.
- Returns `Contradicted` if and only if `ContradictedAttributes` is non-empty.
- Returns `Unknown` if and only if `VerifiedAttributes` is empty AND `ContradictedAttributes` is empty.

**Validates: Requirements 6.1, 6.2, 6.3, 6.4, 6.5**

### Property 8: QueryResponse structural completeness

*For any* call to `POST /api/query` that returns HTTP 200, the response body SHALL be deserializable into a `QueryResponse` object where `Constraints`, `Candidates`, and `Explanation` are all non-null.

**Validates: Requirements 7.6**

### Property 9: EvidencePath minimum depth for matched listings

*For any* `CandidateResult` with `Status == Match` or `Status == PartialMatch`, the `EvidencePath` SHALL contain the family, regional variant, menu listing, and linked evidence source. A restaurant name is included when connected.

**Validates: Requirements 7.1, 7.2**

---

## Error Handling

| Failure scenario | Behaviour |
|---|---|
| Azure OpenAI unavailable (IntentService) | Return HTTP 502 with `{ "error": "Intent extraction failed: <message>" }` |
| Azure OpenAI unavailable (ExplanationService or embedding generation) | Return HTTP 502 with an Azure OpenAI error |
| `RELATE_PREVIEW` not set | Log INFO on startup; stable vector and full-text search fusion works without a preview |
| Relate store unavailable / corrupted | Return HTTP 503 with `{ "error": "Graph store unavailable." }` |
| No dish family recognised in query | Return HTTP 400 with `{ "error": "No recognisable dish family found in query." }` |
| Graph filter returns zero candidates | Return HTTP 200 with empty `Candidates` list and `Explanation = "No matching variants found."` |
| Seed loader finds existing data | Idempotent MERGE operations — no error, no duplicates |

---

## Testing Strategy

### Unit tests (xUnit)

Focus on pure-function components that do not require external services:

- `AssignClaimStatus()` — example-based tests covering all four ClaimStatus branches with concrete attribute sets.
- `MergeAndDeduplicate()` — example-based tests for empty lists, disjoint lists, and overlapping lists.
- Blazor component rendering — verify that `VariantCard` applies the correct CSS class for each ClaimStatus value.
- Error response shapes — verify HTTP 400/502/503 JSON bodies.

### Property-based tests (FsCheck or CsCheck, minimum 100 iterations per property)

Each property test maps to a correctness property in this document. The test must include a comment referencing the property tag.

**Tag format: `Feature: rasaroot, Property N: <property_text>`**

- **Property 1** — SeedLoader idempotence: generate a fresh in-memory Relate session, run LoadAsync twice, assert node and relationship counts are equal.
- **Property 2** — Listing graph inclusion: verify each family result maps to one connected MenuItem and distinct listings remain distinct.
- **Property 3** — Listing avoid evidence: ensure a source-supported avoided attribute yields Contradicted status while preserving that listing in results.
- **Property 4** — Merge deduplication: generate two lists of CandidateResult with arbitrary MenuItem overlap; assert each listing occurs once and same-variant listings remain distinct.
- **Property 5** — WRRF merge: generate overlapping rank orders and assert the score matches equal-weight WRRF (constant 60).
- **Property 6** — Embedding dimensionality: generate random non-empty strings; mock Azure OpenAI to return a fixed 1536-element array; assert length == 1536.
- **Property 7** — ClaimStatus correctness: generate random (VerifiedAttributes, MissingAttributes, ContradictedAttributes) combinations; assert the four exclusive ClaimStatus rules hold.
- **Property 8** — QueryResponse structural completeness: generate random QueryResponse objects; assert JSON round-trip preserves all three top-level fields as non-null.
- **Property 9** — EvidencePath completeness: generate matched listings and assert the path includes family, regional variant, listing, and linked evidence source.

### Integration tests

- Seed a temporary Relate store; verify node/relationship counts, illustrative provenance, and all five application indexes.
- Execute menu and alias searches; verify one candidate per listing, linked restaurant/source metadata, two Kerala Kaya listings as Match, and sweet Sharkkara listings as Contradicted for the explicit avoid query.
- Verify a family-only request has a focused clarification and an unsupported new dish does not reuse stale chat context.
- Execute the full `POST /api/query` pipeline with a mock Azure OpenAI client; verify the `QueryResponse` shape.

### PBT library

Use **FsCheck** (via `FsCheck.Xunit` NuGet package) for all property tests in `RasaRoot.Tests`. Each property test method is annotated with `[Property]` and runs a minimum of 100 iterations.
