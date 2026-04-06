# Setting Up Azure AI Foundry for .NET Agent Apps — Lessons Learned

This document captures the real-world experience of setting up Azure AI Foundry
to host agents using the Microsoft Agent Framework (MAF) and the `Azure.AI.Projects` SDK.

---

## Problem 1: Cannot Create AI Services with Local Auth Disabled via the Portal

**What happened:**
When creating a new Azure AI Services resource in the Azure portal, there is no option
to disable local authentication (API key auth) during creation. The resource creates with
`disableLocalAuth: false` by default.

The MAF samples and security best practices recommend `disableLocalAuth: true` so that all
access goes through Microsoft Entra ID (via `DefaultAzureCredential`). However, the portal
does not expose this setting during resource creation, and changing it after the fact can
cause issues with project creation.

**Workaround:**
Use an ARM template to create the resource with `disableLocalAuth: true` from the start:

```json
{
  "type": "Microsoft.CognitiveServices/accounts",
  "apiVersion": "2025-06-01",
  "properties": {
    "customSubDomainName": "[parameters('accountName')]",
    "disableLocalAuth": true,
    "allowProjectManagement": true
  }
}
```

**Key learning:** The ARM template (or Bicep/Terraform) is the only reliable way to create
an AI Services account with local auth disabled from the start.

---

## Problem 2: Cannot Create a Foundry Project via the Portal When Local Auth Is Disabled

**What happened:**
After deploying the AI Services account with `disableLocalAuth: true`, attempting to create
a Foundry project through the [Azure AI Foundry portal](https://ai.azure.com) fails. The
portal appears to require local authentication to be enabled for project creation.

**Workaround:**
Create the project via the ARM template as well. The project resource requires its own
managed identity:

```json
{
  "type": "Microsoft.CognitiveServices/accounts/projects",
  "apiVersion": "2025-06-01",
  "name": "[concat(parameters('accountName'), '/', parameters('projectName'))]",
  "location": "[parameters('location')]",
  "identity": {
    "type": "SystemAssigned"
  },
  "dependsOn": [
    "[resourceId('Microsoft.CognitiveServices/accounts', parameters('accountName'))]"
  ],
  "properties": {
    "description": "My project description",
    "displayName": "[parameters('projectName')]"
  }
}
```

> **Important:** The `identity` block with `"type": "SystemAssigned"` is **required** on the
> project resource. Without it, the deployment fails with:
> `"Unsupported configuration. To create accounts or projects, you must enable a managed identity on your resource."`

**Key learning:** Both the AI Services account AND the project need managed identities.
The error message is not entirely clear that it's the project resource that's missing the identity.

---

## Problem 3: Project Not Visible in the AI Foundry Portal

**What happened:**
After the ARM template deployed successfully and showed the project in the deployment outputs:

```json
{
  "accountName": { "value": "foundry-kiwf2pfkyfcxa" },
  "endpoint": { "value": "https://foundry-kiwf2pfkyfcxa.cognitiveservices.azure.com/" },
  "projectEndpoint": { "value": "https://foundry-kiwf2pfkyfcxa.cognitiveservices.azure.com/projects/claims-agent" },
  "projectName": { "value": "claims-agent" }
}
```

The project was confirmed to exist via Azure CLI:

```
az resource list --resource-group rg-claims-agent \
  --resource-type "Microsoft.CognitiveServices/accounts/projects" -o table

Name                                ResourceGroup        Location    Type                                           Status
----------------------------------  -------------------  ----------  ---------------------------------------------  ---------
foundry-kiwf2pfkyfcxa/claims-agent  rg-claims-agent      westus      Microsoft.CognitiveServices/accounts/projects  Succeeded
```

However, the project was **not visible** in the [Azure AI Foundry portal](https://ai.azure.com).

**Possible causes:**
- Portal sync delay — ARM-created projects may take time to appear
- The portal may require additional configuration (e.g., a hub resource) to display projects
- The `.cognitiveservices.azure.com` endpoint format may differ from what the portal uses
  (`.services.ai.azure.com`)

**Status:** Under investigation.

---

## Problem 4: Project Endpoint Returns 404

**What happened:**
The ARM template output provided this project endpoint:

```
https://foundry-kiwf2pfkyfcxa.cognitiveservices.azure.com/projects/claims-agent
```

When the `Azure.AI.Projects.AIProjectClient` SDK used this endpoint, the
`AgentAdministrationClient.CreateAgentVersionAsync()` call returned:

```
HTTP 404: NotFound
{"error":{"code":"404","message": "Resource not found"}}
```

**Root cause (likely):**
The ARM template computes the project endpoint by concatenating the account's
`reference().endpoint` (which returns the `.cognitiveservices.azure.com` URL) with
`projects/<name>`. However, the `AIProjectClient` SDK may expect the endpoint in a
different format:

| Source | Endpoint format |
|---|---|
| ARM `reference().endpoint` | `https://<account>.cognitiveservices.azure.com/` |
| ARM computed projectEndpoint | `https://<account>.cognitiveservices.azure.com/projects/<name>` |
| Foundry portal (expected) | `https://<account>.services.ai.azure.com/api/projects/<name>` |

The SDK likely expects the `.services.ai.azure.com` domain and/or the `/api/projects/` path
prefix, not the `.cognitiveservices.azure.com/projects/` format.

**Workaround options:**
1. Try the `.services.ai.azure.com` domain manually:
   ```
   https://foundry-kiwf2pfkyfcxa.services.ai.azure.com/api/projects/claims-agent
   ```
2. Check the portal (if the project becomes visible) for the correct endpoint format
3. Use `az cognitiveservices account show` to find the correct endpoint

---

## Summary of Issues

| # | Issue | Root Cause | Workaround |
|---|---|---|---|
| 1 | Can't disable local auth in portal | Portal doesn't expose `disableLocalAuth` | ARM template |
| 2 | Can't create project when local auth disabled | Portal requires local auth for project creation | ARM template with `identity` on project |
| 3 | ARM-created project not visible in Foundry portal | Portal/ARM sync issue or missing hub config | Verify via `az resource list` |
| 4 | Project endpoint returns 404 | ARM output uses wrong domain/path format | Try `.services.ai.azure.com/api/projects/<name>` |

---

## Recommended ARM Template

The complete ARM template (`foundry.json`) that addresses issues 1 and 2 is included in
this repository. It deploys:

1. **AI Services account** — with `disableLocalAuth: true` and `SystemAssigned` identity
2. **Foundry project** — with its own `SystemAssigned` identity
3. **Model deployment** — `gpt-4o-mini` on GlobalStandard SKU

Deploy with:

```powershell
az group create --name rg-claims-agent --location eastus2

az deployment group create `
  --resource-group rg-claims-agent `
  --template-file foundry.json `
  --parameters accountName=my-claims-foundry location=eastus2
```

After deployment, you may need to manually determine the correct project endpoint format
for the `AIProjectClient` SDK (see Problem 4 above).
