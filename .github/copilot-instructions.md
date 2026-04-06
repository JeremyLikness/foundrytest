# Copilot Instructions — Insurance Claims Agent Platform

## Project Overview

This is a .NET agentic application that processes insurance claims using:

- **MAF** (Microsoft Agent Framework) — multi-agent orchestration with handoff workflows
- **Azure AI Foundry** — hosted model inference and persistent agent hosting
- **MEAI** (Microsoft.Extensions.AI) — AI abstractions, `IChatClient`, function calling
- **MEVD** (Microsoft.Extensions.VectorData) — vector store data model for knowledge bases
- **.NET Aspire** — service orchestration with OpenTelemetry tracing

## Architecture Decisions

### Local Agents (ChatClientAgent) vs. Foundry Persistent Agents

This project intentionally uses **both** patterns to demonstrate when each is appropriate:

**Local agents (triage + 3 specialists)** use `ChatClientAgent` from MAF. Model inference
goes to Azure AI Foundry, but orchestration runs in-process. This is required because
MAF's handoff workflow needs to inject `transfer_to_<agent>` tools into each agent, which
is only possible when the agent runs locally. Foundry persistent agents do NOT support
MAF tool injection.

**The audit agent** uses a Foundry persistent agent (`FoundryAgent` via `Azure.AI.Projects`).
It gets free server-side session memory and built-in file search (RAG) with zero custom code.
This is ideal for the audit use case because: (1) it doesn't participate in handoff workflows,
(2) it needs to remember all prior reviews across the session, and (3) it needs to search
compliance guidelines — all of which Foundry provides out of the box.

### Key rule of thumb

Use `ChatClientAgent` (local) when you need:
- MAF handoff workflows (multi-agent routing)
- Full local debugging with breakpoints
- Custom middleware or MEAI pipeline integration
- Sub-second latency (no server roundtrip)

Use Foundry persistent agents when you need:
- Server-side conversation memory (no database required)
- Built-in RAG / file search (no embedding pipeline required)
- Centrally managed agent definitions (versioned in Foundry)
- The agent doesn't participate in MAF handoff workflows

## Code Patterns

- **Tools** are plain static C# methods decorated with `[Description]` attributes. MEAI's
  `AIFunctionFactory.Create()` wraps them for function calling. Keep tools stateless.
- **Guidelines** use the MEVD `ClaimGuideline` data model with `[VectorStoreKey]`,
  `[VectorStoreData]`, and `[VectorStoreVector]` attributes. The in-memory store is a
  placeholder; in production, swap to Azure AI Search or another MEVD-compatible store.
- **Endpoints** use ASP.NET Core minimal APIs with `MapGroup` for clean route organization.
- **Streaming** uses `IAsyncEnumerable` and Server-Sent Events (SSE) for real-time
  agent handoff visibility.

## Configuration

- The project endpoint comes from `AzureAI:ProjectEndpoint` in config or `AZURE_AI_PROJECT_ENDPOINT` env var.
- Auth uses `DefaultAzureCredential` — no API keys. The ARM template disables local auth.
- Model deployment defaults to `gpt-4o-mini` but is configurable via `AzureAI:ModelDeployment`.

## Testing

- Use the simulated policy data (AUTO-001, PROP-001, HEALTH-001, etc.) for testing.
- PROP-002 is intentionally expired to test the deny path.
- The `/api/claims/stream` SSE endpoint shows real-time agent handoffs.

## Common Pitfalls

- The Foundry project endpoint must use the `.services.ai.azure.com/api/projects/<name>` format,
  NOT the `.cognitiveservices.azure.com/projects/<name>` format. See SETUP-EXPERIENCE.md.
- The ARM template project resource MUST have `"identity": { "type": "SystemAssigned" }` or
  deployment fails with an unclear error message.
- The audit agent creates Foundry resources (agent, vector store, file) on first use and
  cleans them up on app shutdown. If the app crashes, orphaned resources may remain in Foundry.
