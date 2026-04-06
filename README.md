# Insurance Claims Agent Platform

A sample .NET agentic application that processes insurance claims using **local agents** (MAF handoff workflows) and a **Foundry persistent agent** (server-side memory + built-in RAG) — demonstrating when and why to use each pattern.

Built with:

| Technology | Role | Package |
|---|---|---|
| [MAF](https://github.com/microsoft/agent-framework) | Multi-agent orchestration with handoff workflows | `Microsoft.Agents.AI`, `Microsoft.Agents.AI.Workflows` |
| [Azure AI Foundry](https://ai.azure.com) | Model inference + persistent agent hosting | `Azure.AI.Projects`, `Microsoft.Agents.AI.Foundry` |
| [MEAI](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai) | AI abstractions, `IChatClient`, function calling | `Microsoft.Extensions.AI` |
| [MEVD](https://learn.microsoft.com/dotnet/api/microsoft.extensions.vectordata) | Vector store data model for knowledge bases | `Microsoft.Extensions.VectorData.Abstractions` |
| [.NET Aspire](https://learn.microsoft.com/dotnet/aspire/) | Service orchestration + OpenTelemetry | Aspire AppHost + ServiceDefaults |

---

## Quick Start

> **Prerequisites:** [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli), an Azure subscription.

```bash
# 1. Clone and deploy Azure resources
git clone <repo-url> && cd <repo-name>
az login
az group create --name rg-claims-agent --location eastus2
az deployment group create \
  --resource-group rg-claims-agent \
  --template-file foundry.json \
  --parameters accountName=my-claims-foundry location=eastus2

# 2. Grant yourself access (replace <subscription-id>)
USER_ID=$(az ad signed-in-user show --query id -o tsv)
az role assignment create \
  --assignee $USER_ID \
  --role "Cognitive Services User" \
  --scope "/subscriptions/<subscription-id>/resourceGroups/rg-claims-agent/providers/Microsoft.CognitiveServices/accounts/my-claims-foundry"

# 3. Get the project endpoint
az deployment group show \
  --resource-group rg-claims-agent \
  --name foundry \
  --query properties.outputs.projectEndpoint.value -o tsv

# 4. Run the app
export AZURE_AI_PROJECT_ENDPOINT="https://my-claims-foundry.services.ai.azure.com/api/projects/claims-agent"
dotnet run --project ClaimsAgent/ClaimsAgent.AppHost

# 5. Submit a test claim (replace port with your actual port from the console output)
curl -X POST https://localhost:7052/api/claims/submit \
  -H "Content-Type: application/json" \
  -d '{"claimType":"Auto","policyNumber":"AUTO-001","description":"Rear-end collision on highway, bumper damaged","estimatedAmount":3500}'
```

See [ClaimsAgent/README.md](ClaimsAgent/README.md) for detailed setup, all test data, and PowerShell equivalents.

---

## Why Two Agent Patterns? Local vs. Foundry Persistent Agents

This project intentionally uses **both** local agents and a Foundry persistent agent to demonstrate
the trade-offs. Understanding _when_ to use each is the most important architectural decision when
building .NET agentic apps with Foundry.

### The Decision: Where Does Agent Logic Run?

```
┌─────────────────────────────────────────────────────────────────────────┐
│                        Azure AI Foundry                                │
│                   (model inference for ALL agents)                     │
│                                                                       │
│   ┌───────────────────────────────┐  ┌────────────────────────────┐   │
│   │  Model Deployment (gpt-4o-mini) │  │  Persistent Agent Runtime  │   │
│   │  Used by: local agents         │  │  Used by: audit agent      │   │
│   │  via IChatClient               │  │  - Server-side memory      │   │
│   │                                │  │  - Built-in file search    │   │
│   └───────────────────────────────┘  │  - Vector store (auto)     │   │
│                                      └────────────────────────────┘   │
└───────────────────┬──────────────────────────────┬────────────────────┘
                    │                              │
    ┌───────────────┴───────────────┐   ┌──────────┴──────────────────┐
    │  LOCAL AGENTS (in-process)    │   │  FOUNDRY PERSISTENT AGENT   │
    │                               │   │                             │
    │  TriageAgent ──handoff──┐     │   │  AuditAgent                 │
    │       │                 │     │   │  - Reviews claim decisions  │
    │  AutoSpecialist ←───────┤     │   │  - Searches guidelines      │
    │  PropertySpecialist ←───┤     │   │  - Remembers all reviews    │
    │  HealthSpecialist ←─────┘     │   │  - Detects cross-claim      │
    │                               │   │    patterns                 │
    │  MAF injects transfer tools   │   │                             │
    │  MEAI provides IChatClient    │   │  No MAF tools possible      │
    │  Full local debugging         │   │  No local debugging         │
    └───────────────────────────────┘   └─────────────────────────────┘
```

### Local Agents (ChatClientAgent) — Used for Triage + Specialists

The four claims-processing agents use `ChatClientAgent` from MAF. **Model inference** goes
to Azure AI Foundry (via `IChatClient` → `AzureOpenAIClient`), but **orchestration runs
in-process** in the ASP.NET Core app.

**Why local?** Because MAF's handoff workflow pattern (`AgentWorkflowBuilder.CreateHandoffBuilderWith`)
needs to inject `transfer_to_<agent>` tool calls into each agent. This tool injection is only
possible when the agent runs locally — MAF cannot modify the tool set of a remote Foundry agent.

What you get with local agents:
- ✅ **MAF handoff workflows** — triage → specialist routing with auto-injected transfer tools
- ✅ **Full local debugging** — set breakpoints in tool functions, step through agent logic
- ✅ **MEAI pipeline integration** — middleware, filters, telemetry on `IChatClient`
- ✅ **Sub-second orchestration** — no server roundtrip for agent-to-agent handoffs
- ✅ **Aspire integration** — full distributed tracing in the Aspire dashboard

What you give up:
- ❌ **No server-side memory** — you manage conversation state yourself (in-memory, Redis, Cosmos)
- ❌ **No built-in RAG** — you build the embedding pipeline, vector store, and retrieval code
- ❌ **Agent definitions compiled into your app** — no central management or versioning in Foundry

### Foundry Persistent Agent (FoundryAgent) — Used for Audit

The audit agent uses `FoundryAgent` via `Azure.AI.Projects`. It runs on Foundry's server-side
agent runtime. The agent definition, conversation sessions, and file search all live in Foundry.

**Why Foundry?** Because the audit agent benefits enormously from two features that Foundry
provides with zero code:

1. **Persistent memory** — The agent session lives server-side and remembers ALL prior reviews.
   It can spot patterns across claims (same policyholder, repeated claims, suspicious timing)
   without us managing a conversation history database. Building this ourselves would require
   ~30 lines of persistence code + a database.

2. **Built-in file search (RAG)** — We upload the claims guidelines file, Foundry creates a
   vector store, chunks it, embeds it, and the agent searches it automatically during inference.
   Building this ourselves would require: chunking logic, an embedding model deployment,
   embedding generation, a vector database, retrieval code, and prompt augmentation — easily
   100+ lines of code and additional Azure resources.

What you get with Foundry persistent agents:
- ✅ **Server-side conversation memory** — zero persistence code
- ✅ **Built-in RAG** — upload a file, get semantic search for free
- ✅ **Centrally managed agent** — versioned and auditable in Foundry
- ✅ **Sharable across apps** — multiple services can use the same agent definition

What you give up:
- ❌ **No MAF tool injection** — cannot participate in handoff workflows
- ❌ **No local debugging** — agent logic runs on the server; you debug the inputs/outputs
- ❌ **Server roundtrip latency** — every call goes to Foundry's agent runtime
- ❌ **Resource lifecycle management** — agent, vector store, and files must be cleaned up

### Decision Matrix

| Question | → Local Agent | → Foundry Persistent Agent |
|---|---|---|
| Does it need MAF handoff workflows? | **Yes** — only option | No |
| Does it need to remember past conversations? | You manage state | **Built-in** |
| Does it need RAG / file search? | You build the pipeline | **Built-in** |
| Do you need local debugging? | **Yes** — full breakpoints | No — server-side only |
| Is sub-second latency critical? | **Yes** — in-process | No — server roundtrip |
| Should the agent be shared across apps? | No — compiled in | **Yes** — centrally managed |
| Does it need MEAI middleware/filters? | **Yes** — full pipeline | No — bypasses MEAI |

---

## Nuances, Caveats & Surprises

Things we discovered while building this that aren't obvious from the documentation.

### 🔧 Setup Surprises

1. **Endpoint format matters.** The ARM template's `reference().endpoint` returns
   `https://<name>.cognitiveservices.azure.com/` but the `AIProjectClient` SDK expects
   `https://<name>.services.ai.azure.com/api/projects/<project>`. These are NOT the same
   domain or path structure. The ARM template in this repo outputs the correct format.

2. **ARM-created projects may not appear in the Foundry portal.** The project exists
   (confirmed via `az resource list`) but the [AI Foundry portal](https://ai.azure.com) may
   not show it immediately. This is a known portal sync issue.

3. **Disabling local auth requires ARM/Bicep.** The Azure portal doesn't expose
   `disableLocalAuth` during resource creation. You must use infrastructure-as-code.
   See [SETUP-EXPERIENCE.md](SETUP-EXPERIENCE.md) for the full story.

4. **Projects need their own managed identity.** The `identity` block with
   `"type": "SystemAssigned"` is required on the project resource, not just the parent
   account. The error message (`"you must enable a managed identity on your resource"`)
   doesn't clearly indicate _which_ resource.

### ⚠️ Runtime Caveats

5. **Foundry agent cleanup on crash.** The audit agent creates a Foundry agent definition,
   vector store, and uploaded file on first use. The app cleans these up on graceful shutdown
   (`IHostApplicationLifetime.ApplicationStopping`). If the app crashes, these resources are
   orphaned in Foundry. In production, consider using Foundry's agent management APIs for
   periodic cleanup, or create agents at deployment time rather than at startup.

6. **Handoff tool names are convention-based.** MAF generates `transfer_to_AutoClaimsSpecialist`,
   `transfer_to_PropertyClaimsSpecialist`, etc. automatically. The agent names you pass to
   `ChatClientAgent` become the tool names. Don't use spaces or special characters in agent names.

7. **Streaming events include triage.** The `/api/claims/stream` SSE endpoint emits events
   for the triage agent's initial classification _and_ the specialist's processing. The triage
   agent doesn't produce substantive content — it just picks a specialist and hands off.

8. **In-memory state only.** Processed claims are stored in a `ConcurrentDictionary` and lost
   on restart. This is intentional for a sample — in production, persist to a database.

### 📐 Architecture Observations

9. **The "hybrid" pattern is the sweet spot.** Using local agents for orchestration + Foundry
   agents for stateful/RAG tasks gives you the best of both worlds. You get MAF's multi-agent
   patterns with full debugging AND Foundry's managed infrastructure where it adds genuine value.

10. **MEVD is a schema, not a runtime.** The `ClaimGuideline` class uses MEVD attributes
    (`[VectorStoreKey]`, `[VectorStoreData]`, `[VectorStoreVector]`) to define the vector store
    schema. In this sample, the store is in-memory. To make it production-ready, swap to Azure
    AI Search, Qdrant, or another MEVD-compatible provider — the model stays the same.

11. **MEAI's `AIFunctionFactory.Create()` inspects `[Description]` attributes.** Your tool
    methods and parameters must have `[Description]` attributes — the LLM uses these to decide
    when and how to call the tools. Missing descriptions produce working but poorly-targeted
    function calls.

---

## Learn More

| Topic | Resource |
|---|---|
| **MAF handoff workflows** | [Agent Framework docs](https://github.com/microsoft/agent-framework) |
| **MEAI function calling** | [Microsoft.Extensions.AI docs](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai) |
| **MEVD vector store model** | [Microsoft.Extensions.VectorData docs](https://learn.microsoft.com/dotnet/api/microsoft.extensions.vectordata) |
| **Azure AI Foundry agents** | [Foundry Agent Service](https://learn.microsoft.com/azure/ai-services/agents/) |
| **Azure.AI.Projects SDK** | [Azure AI Projects for .NET](https://learn.microsoft.com/dotnet/api/overview/azure/ai.projects-readme) |
| **.NET Aspire** | [Aspire docs](https://learn.microsoft.com/dotnet/aspire/) |
| **DefaultAzureCredential** | [Azure Identity docs](https://learn.microsoft.com/dotnet/api/azure.identity.defaultazurecredential) |
| **Full-Stack Agent Platform scenario** | [dotnet-ai-scenarios](https://github.com/JeremyLikness/dotnet-ai-scenarios/blob/master/scenarios/full-stack-agent-platform.md) |
| **Setup friction we encountered** | [SETUP-EXPERIENCE.md](SETUP-EXPERIENCE.md) — detailed first-run experience |

---

## Project Structure

```
├── .github/
│   └── copilot-instructions.md         # Copilot context for this project
├── foundry.json                        # ARM template (AI Services + project + model)
├── SETUP-EXPERIENCE.md                 # First-run setup experience and workarounds
├── README.md                           # ← you are here
└── ClaimsAgent/
    ├── ClaimsAgent.sln
    ├── README.md                       # Build & run instructions, API usage, test data
    ├── ClaimsAgent.AppHost/            # Aspire orchestrator
    ├── ClaimsAgent.ServiceDefaults/    # Shared Aspire config + OpenTelemetry
    └── ClaimsAgent.Api/               # Main API with agents
        ├── Program.cs                  # DI setup — both agent patterns wired here
        ├── Agents/
        │   ├── ClaimsAgentFactory.cs   # Local agents: triage + 3 specialists (MAF handoff)
        │   ├── ClaimsAuditAgent.cs     # Foundry persistent agent: audit reviewer
        │   ├── ClaimsProcessingService.cs  # Runs claims through workflow + audit
        │   └── ClaimGuidelinesStore.cs # In-memory knowledge base (MEVD-ready schema)
        ├── Endpoints/
        │   └── ClaimsEndpoints.cs      # REST API + SSE streaming endpoint
        ├── Models/
        │   ├── ClaimModels.cs          # Domain models + JSON serialization
        │   └── ClaimGuideline.cs       # MEVD vector store schema
        └── Tools/
            ├── PolicyTools.cs          # Policy lookup + claim history (simulated)
            └── AssessmentTools.cs      # Cost estimation by claim type (simulated)
```

## Cleanup

Delete all Azure resources when done:

```bash
az group delete --name rg-claims-agent --yes --no-wait
```
