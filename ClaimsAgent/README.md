# Insurance Claims Agent — Build & Run Guide

> **Looking for architecture rationale?** See the [root README](../README.md) for why this project
> uses both local agents and Foundry persistent agents, the trade-offs, and lessons learned.

## What This App Does

You submit an insurance claim → a **triage agent** classifies it (auto, property, or health) →
hands off to a **specialist agent** that looks up the policy, estimates costs, and makes a
recommendation → an **audit agent** reviews the decision against compliance guidelines.

```
POST /api/claims/submit
  → Triage Agent (classifies claim type)
    → Specialist Agent (looks up policy, estimates costs, recommends approve/deny)
      → Audit Agent (checks compliance, spots fraud patterns)
        → JSON response with decision + audit report
```

The triage and specialist agents run locally via MAF handoff workflows. The audit agent runs as
a Foundry persistent agent with server-side memory and built-in file search (RAG).

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (or .NET 9+)
- [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) (`az`)
- An Azure subscription

---

## Setup — Azure AI Foundry

The ARM template at the repo root (`foundry.json`) deploys **everything** you need in Azure:

| Resource | What it creates |
|---|---|
| **AI Services account** | `Microsoft.CognitiveServices/accounts` (kind: `AIServices`, local auth disabled) |
| **Foundry project** | `Microsoft.CognitiveServices/accounts/projects` (named `claims-agent`) |
| **Model deployment** | `gpt-4o-mini` on GlobalStandard SKU (10K TPM) |

### Step 1 — Deploy the ARM template

All commands below assume you are in the **repo root** (the folder containing `foundry.json` and `ClaimsAgent/`).

**PowerShell:**

```powershell
# Sign in to Azure
az login

# Create a resource group (choose a region that supports gpt-4o-mini, e.g. eastus2)
az group create --name rg-claims-agent --location eastus2

# Deploy — replace "my-claims-foundry" with a globally-unique name
az deployment group create `
  --resource-group rg-claims-agent `
  --template-file foundry.json `
  --parameters accountName=my-claims-foundry location=eastus2
```

**Bash / macOS / Linux:**

```bash
az login
az group create --name rg-claims-agent --location eastus2
az deployment group create \
  --resource-group rg-claims-agent \
  --template-file foundry.json \
  --parameters accountName=my-claims-foundry location=eastus2
```

### Step 2 — Get the project endpoint

The deployment outputs the project endpoint. Retrieve it:

**PowerShell:**

```powershell
$projectEndpoint = az deployment group show `
  --resource-group rg-claims-agent `
  --name foundry `
  --query properties.outputs.projectEndpoint.value -o tsv

Write-Host "Project endpoint: $projectEndpoint"
```

**Bash:**

```bash
az deployment group show \
  --resource-group rg-claims-agent \
  --name foundry \
  --query properties.outputs.projectEndpoint.value -o tsv
```

The endpoint looks like:

```
https://my-claims-foundry.services.ai.azure.com/api/projects/claims-agent
```

> **Can't find it?** You can also see it in the [Azure AI Foundry portal](https://ai.azure.com):
> open your project → **Management → Project** → **Project endpoint**.

### Step 3 — Grant yourself access

The template disables API keys (`disableLocalAuth: true`), so you authenticate with
Microsoft Entra ID via `DefaultAzureCredential`. Your identity needs the
**Cognitive Services User** role:

**PowerShell:**

```powershell
$userId = az ad signed-in-user show --query id -o tsv
$scope = "/subscriptions/<your-subscription-id>/resourceGroups/rg-claims-agent/providers/Microsoft.CognitiveServices/accounts/my-claims-foundry"

az role assignment create `
  --assignee $userId `
  --role "Cognitive Services User" `
  --scope $scope
```

**Bash:**

```bash
USER_ID=$(az ad signed-in-user show --query id -o tsv)
SCOPE="/subscriptions/<your-subscription-id>/resourceGroups/rg-claims-agent/providers/Microsoft.CognitiveServices/accounts/my-claims-foundry"

az role assignment create \
  --assignee $USER_ID \
  --role "Cognitive Services User" \
  --scope $SCOPE
```

> Replace `<your-subscription-id>` with your actual subscription ID.  
> You can find it with: `az account show --query id -o tsv`

### Step 4 — (Optional) Verify the model deployment

The ARM template deploys `gpt-4o-mini` automatically. To confirm:

1. Go to [ai.azure.com](https://ai.azure.com) → select your project
2. Click **Models + endpoints** in the left nav
3. Confirm `gpt-4o-mini` appears in the deployments list

To use a different model, redeploy with a different `modelName`:

```powershell
az deployment group create `
  --resource-group rg-claims-agent `
  --template-file foundry.json `
  --parameters accountName=my-claims-foundry modelName=gpt-4o
```

---

## Setup — Configure and Run the App

### Step 5 — Set the project endpoint

Choose **one** of these methods:

**Option A — Environment variable (recommended for development):**

```powershell
# Use the value you retrieved in Step 2
$env:AZURE_AI_PROJECT_ENDPOINT = "https://my-claims-foundry.services.ai.azure.com/api/projects/claims-agent"
```

**Option B — Edit `appsettings.json`:**

Open `ClaimsAgent/ClaimsAgent.Api/appsettings.json` and fill in the `ProjectEndpoint`:

```json
{
  "AzureAI": {
    "ProjectEndpoint": "https://my-claims-foundry.services.ai.azure.com/api/projects/claims-agent",
    "ModelDeployment": "gpt-4o-mini"
  }
}
```

> The app reads configuration in this order:
> `appsettings.json` → `AZURE_AI_PROJECT_ENDPOINT` env var → throws if neither is set.
> The model deployment defaults to `gpt-4o-mini` if not specified.

### Step 6 — Run the app

```powershell
# Make sure you're logged in (DefaultAzureCredential uses your az login session)
az login

# Option 1: Run via Aspire (recommended — gives you the dashboard with distributed tracing)
dotnet run --project ClaimsAgent/ClaimsAgent.AppHost

# Option 2: Run the API directly (no Aspire dashboard)
dotnet run --project ClaimsAgent/ClaimsAgent.Api
```

When using Aspire, the dashboard URL is printed in the console (typically `https://localhost:17xxx`).
The Claims API port is shown in the Aspire dashboard or in `ClaimsAgent.Api/Properties/launchSettings.json`.

---

## Usage

> **Important:** Replace `https://localhost:7052` in the examples below with the actual port
> shown in your console output or Aspire dashboard.

### Submit a claim

**Auto claim (PowerShell):**

```powershell
Invoke-RestMethod -Uri https://localhost:7052/api/claims/submit -Method Post `
  -ContentType "application/json" `
  -Body '{"claimType":"Auto","policyNumber":"AUTO-001","description":"Rear-end collision on highway, bumper and trunk damaged","estimatedAmount":3500}'
```

**Auto claim (curl / bash):**

```bash
curl -X POST https://localhost:7052/api/claims/submit \
  -H "Content-Type: application/json" \
  -d '{"claimType":"Auto","policyNumber":"AUTO-001","description":"Rear-end collision on highway, bumper and trunk damaged","estimatedAmount":3500}'
```

**Property claim:**

```powershell
Invoke-RestMethod -Uri https://localhost:7052/api/claims/submit -Method Post `
  -ContentType "application/json" `
  -Body '{"claimType":"Property","policyNumber":"PROP-001","description":"Roof damaged by storm, multiple shingles missing and water leak","estimatedAmount":12000}'
```

**Health claim:**

```powershell
Invoke-RestMethod -Uri https://localhost:7052/api/claims/submit -Method Post `
  -ContentType "application/json" `
  -Body '{"claimType":"Health","policyNumber":"HEALTH-001","description":"Emergency room visit for broken arm, X-ray and cast","estimatedAmount":4500}'
```

**Expired policy (should be denied):**

```powershell
Invoke-RestMethod -Uri https://localhost:7052/api/claims/submit -Method Post `
  -ContentType "application/json" `
  -Body '{"claimType":"Property","policyNumber":"PROP-002","description":"Vandalism damage to front door","estimatedAmount":5000}'
```

### Stream agent processing in real time (SSE)

Watch the triage → specialist handoff happen live:

```bash
curl -N -X POST https://localhost:7052/api/claims/stream \
  -H "Content-Type: application/json" \
  -d '{"claimType":"Auto","policyNumber":"AUTO-001","description":"Hail damage to roof and hood","estimatedAmount":3000}'
```

Events arrive as Server-Sent Events:
```
event: claim_received
data: {"EventType":"claim_received","Source":"a1b2c3d4","Data":"Claim a1b2c3d4 received..."}

event: triage_start
data: {"EventType":"triage_start","Source":"ClaimsTriageAgent","Data":"Agent 'ClaimsTriageAgent' is now processing..."}

event: specialist_start
data: {"EventType":"specialist_start","Source":"AutoClaimsSpecialist","Data":"Agent 'AutoClaimsSpecialist' is now processing..."}

event: agent_response
data: {"EventType":"agent_response","Source":"AutoClaimsSpecialist","Data":"Policy AUTO-001 verified..."}

event: claim_complete
data: {"EventType":"claim_complete","Source":"a1b2c3d4","Data":"{...full result JSON...}"}
```

### Query results

```powershell
# Get all processed claims
Invoke-RestMethod -Uri https://localhost:7052/api/claims

# Get a specific claim by ID (returned in the submit response)
Invoke-RestMethod -Uri https://localhost:7052/api/claims/a1b2c3d4

# Health check
Invoke-RestMethod -Uri https://localhost:7052/api/claims/health
```

### Example response

The response includes both the specialist's assessment and the audit agent's compliance review:

```json
{
  "claimId": "a1b2c3d4",
  "status": "Approved",
  "summary": "Policy AUTO-001 verified as active. Coverage limit: $50,000. Damage assessment: minor body damage, estimated repair $2,500-$3,500. Deductible: $500. Recommended payout: $3,000.",
  "specialistAgent": "AutoClaimsSpecialist",
  "recommendation": "Recommendation: Approve claim for $3,000 ($3,500 minus $500 deductible)",
  "audit": {
    "claimId": "a1b2c3d4",
    "verdict": "PASS",
    "auditReport": "COMPLIANCE: Decision aligns with Auto Claims Processing Guidelines...",
    "reviewedAt": "2026-04-06T20:15:00Z"
  }
}
```

---

## Test Data

The app includes simulated policy data so you can test without real data:

| Policy Number | Holder         | Type     | Coverage  | Deductible | Status   |
|---------------|----------------|----------|-----------|------------|----------|
| `AUTO-001`    | Alice Johnson  | Auto     | $50,000   | $500       | Active   |
| `AUTO-002`    | Bob Smith      | Auto     | $75,000   | $1,000     | Active   |
| `PROP-001`    | Carol Davis    | Property | $300,000  | $2,500     | Active   |
| `PROP-002`    | Dan Wilson     | Property | $500,000  | $5,000     | **Expired** |
| `HEALTH-001`  | Eve Martinez   | Health   | $100,000  | $250       | Active   |
| `HEALTH-002`  | Frank Lee      | Health   | $200,000  | $500       | Active   |

> Try submitting a claim for `PROP-002` — the specialist agent should detect the expired policy and deny the claim.

---

## API Endpoints

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/claims/submit` | Submit a claim for processing (returns JSON) |
| `POST` | `/api/claims/stream` | Submit a claim and stream agent events via SSE |
| `GET` | `/api/claims` | Get all processed claims |
| `GET` | `/api/claims/{claimId}` | Get a specific claim result |
| `GET` | `/api/claims/health` | Health check |

---

## Project Structure

```
<repo-root>/
├── foundry.json                            # ARM template (AI Services + project + model)
├── SETUP-EXPERIENCE.md                     # Setup experience & workarounds
├── README.md                               # Architecture rationale & decision guide
└── ClaimsAgent/
    ├── ClaimsAgent.sln
    ├── README.md                           # ← you are here (build & run guide)
    ├── ClaimsAgent.AppHost/               # Aspire orchestrator
    │   └── AppHost.cs
    ├── ClaimsAgent.ServiceDefaults/       # Shared Aspire config + OpenTelemetry
    └── ClaimsAgent.Api/                   # Main API with agents
        ├── Program.cs                      # DI setup — both agent patterns wired here
        ├── appsettings.json                # AzureAI config (ProjectEndpoint, ModelDeployment)
        ├── Agents/
        │   ├── ClaimsAgentFactory.cs       # LOCAL: 4 agents + MAF handoff workflow
        │   ├── ClaimsAuditAgent.cs         # FOUNDRY: persistent audit agent + file search
        │   ├── ClaimsProcessingService.cs  # Runs claims through workflow + audit pipeline
        │   └── ClaimGuidelinesStore.cs     # In-memory knowledge base (MEVD-ready schema)
        ├── Endpoints/
        │   └── ClaimsEndpoints.cs          # REST API + SSE streaming endpoint
        ├── Models/
        │   ├── ClaimModels.cs              # Claim, Policy, ClaimSubmission, ClaimResult
        │   └── ClaimGuideline.cs           # MEVD vector store schema
        └── Tools/
            ├── PolicyTools.cs              # LookupPolicy(), GetClaimHistory()
            └── AssessmentTools.cs          # EstimateVehicleRepair(), EstimatePropertyDamage(), CheckMedicalCoverage()
```

## Technologies

| Technology | Role in this app | NuGet Package |
|---|---|---|
| **MAF** | Local agent orchestration — triage → specialist handoff workflow | `Microsoft.Agents.AI`, `Microsoft.Agents.AI.Workflows` |
| **Azure AI Foundry** | Model inference (all agents) + persistent audit agent hosting | `Microsoft.Agents.AI.Foundry`, `Azure.AI.Projects`, `Azure.AI.Projects.Agents` |
| **MEAI** | AI abstractions, `IChatClient`, function calling (tools) | `Microsoft.Extensions.AI`, `Microsoft.Extensions.AI.OpenAI` |
| **MEVD** | Data model for claim guidelines (vector store ready) | `Microsoft.Extensions.VectorData.Abstractions` |
| **.NET Aspire** | Service orchestration, health checks, OpenTelemetry tracing | Aspire AppHost + ServiceDefaults |
| **Azure.Identity** | `DefaultAzureCredential` for keyless auth (no API keys) | `Azure.Identity` |

## How It Works

1. You `POST /api/claims/submit` with a claim (type, policy number, description, estimated amount).
2. The **ClaimsProcessingService** sends the claim to the MAF handoff workflow.
3. The **Triage Agent** (local, using Foundry model inference) classifies the claim type and hands off to a specialist.
4. The **Specialist Agent** (local, Auto/Property/Health) uses its MEAI tools to:
   - Look up the policy (`PolicyTools.LookupPolicy`)
   - Check claim history (`PolicyTools.GetClaimHistory`)
   - Estimate costs (`AssessmentTools.EstimateVehicleRepair` / `EstimatePropertyDamage` / `CheckMedicalCoverage`)
5. The specialist returns a structured assessment with a recommendation (approve / deny / needs more info).
6. The **Audit Agent** (Foundry persistent agent) reviews the decision:
   - Searches the uploaded guidelines file via Foundry's built-in vector search
   - Checks for compliance issues, fraud indicators, and calculation errors
   - Remembers all prior reviews (server-side session) to spot cross-claim patterns
7. The API returns the result as JSON, including the audit verdict (PASS / FLAG / FAIL).

## Cleanup

Delete all Azure resources when done:

```powershell
az group delete --name rg-claims-agent --yes --no-wait
```
