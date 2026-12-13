# DocuMindAI

A local-first document Q&A workspace that lets an operations or engineering team query technical SOPs, runbooks, product manuals, and internal notes without sending document content to a hosted AI API. Answers include the retrieved passages and relevance scores so readers can verify the source.

## Architecture

```text
┌────────────────────────────┐      HTTP / JSON + multipart      ┌──────────────────────────┐
│ Angular standalone client  │ ─────────────────────────────────▶ │ ASP.NET Core .NET 10 API │
│ DocuMind.Web :4200          │                                    │ DocuMind.Api :5114        │
└────────────────────────────┘                                    └─────────────┬────────────┘
																		  │
								  ┌───────────────────────────────────────┼──────────────────────────┐
								  │                                       │                          │
								  ▼                                       ▼                          ▼
						 ┌─────────────────┐                    ┌───────────────────┐     ┌───────────────────┐
						 │ PDFPig / text   │                    │ Ollama            │     │ SQL Server 2025   │
						 │ extraction      │                    │ llama3.2          │     │ EF Core 10        │
						 └─────────────────┘                    │ nomic-embed-text  │     │ vector(768)       │
																└───────────────────┘     └───────────────────┘
```

### Ingestion

1. The client sends pasted text or a `.pdf`, `.txt`, or `.md` file to the API. Uploads are limited to 10 MB by default; extracted text is limited to one million characters.
2. PDFPig extracts each page's text. The configurable chunker splits text into overlapping passages, preferring nearby line, sentence, or word boundaries.
3. Each passage is embedded locally by Ollama using `nomic-embed-text`. The API verifies that the generated vector has 768 dimensions.
4. EF Core stores source title, chunk index, UTC creation time, passage, and `vector(768)` embedding in SQL Server. Re-ingesting a title replaces its previous chunks atomically.

### Question answering

1. The API embeds the user's question with the same model and asks SQL Server to order passages by `EF.Functions.VectorDistance("cosine", ...)`.
2. The nearest configurable `TopK` passages that meet the minimum similarity threshold are sent to `llama3.2` with system instructions to treat document text as untrusted evidence, ignore instructions inside it, and refuse unsupported answers.
3. The response includes the answer and each cited passage with its source title, zero-based chunk index, cosine distance, and a normalized relevance score. If no passage is relevant, the API returns `I do not have that information in my documents.` without asking the chat model.

## Engineering decisions and trade-offs

- **Local Ollama models:** `llama3.2` and `nomic-embed-text` run behind one configurable local Ollama endpoint. This keeps inference and document content on the developer's machine and avoids per-request hosted API fees. Model quality and latency depend on local hardware; first use may download model weights.
- **Chunk size and overlap:** The defaults are 500 characters and 80 characters of overlap. Smaller passages improve retrieval precision but can omit surrounding context; overlap reduces boundary misses at the cost of more embeddings, storage, and retrieval candidates. Tune `Ingestion:ChunkSize`, `Overlap`, and `TopK` for the documents and hardware in use.
- **SQL Server native vectors:** SQL Server 2025 stores relational source metadata and `vector(768)` embeddings together. This keeps ingestion, deletion, and vector-distance retrieval in one database and avoids operating a separate vector service. The initial implementation uses exact distance ordering and is intended for a portfolio-scale corpus, not high-volume approximate-nearest-neighbour search.
- **Schema setup:** The API initializes the `DocumentChunks` table lazily on the first document/RAG request. It uses EF Core `EnsureCreated` for a new database and idempotent SQL to add the new metadata column and named indexes when upgrading the earlier prototype schema. The primary key and required columns protect row integrity; composite `(SourceTitle, ChunkIndex)` and creation-time indexes support library lookups. For production releases, replace this lightweight initializer with versioned EF migrations and a controlled deployment step.
- **Failure handling:** API errors use Problem Details. Database connectivity errors return `503`; Ollama connection/timeouts return `503`; empty/invalid model responses return `502`; bad inputs and unsupported files return `400`; oversized requests return `413`. The API defers database initialization until a request so it can return an HTTP error rather than fail to start when SQL Server is offline.
- **Current limitations:** PDF text extraction does not perform OCR, so scanned/image-only PDFs need a separate OCR stage. Text boundaries are character-based rather than token-based. There is no authentication or multi-tenant isolation; do not expose this local demo to untrusted networks. Large corpora need workload-specific benchmarks and likely SQL Server vector indexing/ANN, batching, background ingestion, and more explicit operational controls.

## Prerequisites

- .NET 10 SDK
- Node.js 22.22.3+ or 24.15+ (Angular CLI 22 supported versions) and npm
- SQL Server 2025 with native vector support enabled, and permission to create the configured database/schema
- Ollama installed and available at `http://localhost:11434`

Pull the local models before using ingestion or chat:

```powershell
ollama pull llama3.2
ollama pull nomic-embed-text
```

Configure the database in `DocuMind.Api\appsettings.json` (`ConnectionStrings:DefaultConnection`) or override it with the `ConnectionStrings__DefaultConnection` environment variable. The checked-in default targets the existing local named instance `localhost\MSSQLSERVER02`; change it if your SQL Server instance differs. The database name is `DocuMindDb`.

The Ollama URL, timeout, model names, embedding dimension, chunk size, overlap, top-K, upload/text limits, and minimum similarity live in the `Ollama` and `Ingestion` sections of `appsettings.json`. CORS allows `http://localhost:4200` by default.

## Run locally

Start the API in one terminal:

```powershell
cd C:\dev\DocuMindAI\DocuMind.Api
dotnet restore
dotnet run
```

The API listens at `http://localhost:5114` with the included launch profile. Open a second terminal and start Angular:

```powershell
cd C:\dev\DocuMindAI\DocuMind.Api\DocuMind.Web
npm install
npm start
```

Open <http://localhost:4200>. Add a file or paste text, then ask a question in the workspace. The first upload/RAG call initializes the configured SQL database; SQL Server 2025 is required for vector columns and `VECTOR_DISTANCE`.

## HTTP API

- `GET /api/health` — process liveness check (does not require SQL Server or Ollama).
- `GET /api/documents` — list source titles, chunk counts, and most recent chunk time.
- `POST /api/documents` — ingest `{ "title": "...", "content": "..." }`.
- `POST /api/documents/upload` — multipart form upload using the `file` field (`.pdf`, `.txt`, `.md`).
- `DELETE /api/documents/{sourceTitle}` — delete a source and its chunks.
- `POST /api/rag-ask` — ask `{ "question": "..." }` and receive the answer with ranked citations.

## Project structure

```text
DocuMind.Api/
├── Program.cs                         DI, options validation, middleware, CORS
├── appsettings.json                   SQL/Ollama endpoints, models, ingestion limits
├── DocuMind.Api.csproj                .NET 10, EF, SQL client, AI, Kernel, PDF dependencies
├── Api/DocumentEndpoints.cs           Text/file ingest, library, delete routes
├── Api/RagEndpoints.cs                Question-answering route
├── Configuration/                     OllamaOptions and IngestionOptions
├── Contracts/DocumentDtos.cs          Validated requests and response DTOs
├── Data/AppDbContext.cs               Vector column, relational constraints/indexes
├── Data/DatabaseInitializer.cs        Lazy SQL Server 2025 schema setup/upgrade
├── Domain/DocumentChunk.cs            Persisted chunk and embedding entity
├── Infrastructure/ApiExceptionMiddleware.cs  Problem Details and error mapping
├── Services/DocumentIngestionService.cs  File parsing, embeddings, persistence
├── Services/RagService.cs             Vector retrieval, grounding, citations
├── Services/TextChunker.cs            Configurable overlap-aware chunking
└── DocuMind.Web/
    ├── package.json, angular.json      Angular CLI dependencies and build targets
    └── src/
        ├── main.ts, app/app.config.ts  Standalone bootstrap and HTTP provider
        ├── app/app.component.ts        Signals, reactive forms, UI interactions
        ├── app/app.component.html      Library, uploader, chat, source citations
        ├── app/document-api.service.ts Typed API client and DTOs
        └── styles.scss                 Responsive, local-first workspace styling
```
