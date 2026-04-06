using Azure.AI.OpenAI;
using Azure.AI.Projects;
using Azure.Identity;
using ClaimsAgent.Api.Agents;
using ClaimsAgent.Api.Endpoints;
using Microsoft.Extensions.AI;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// ┌──────────────────────────────────────────────────────────────────────┐
// │ CONFIGURATION                                                       │
// │ Project endpoint must use .services.ai.azure.com format, NOT        │
// │ .cognitiveservices.azure.com — see SETUP-EXPERIENCE.md              │
// └──────────────────────────────────────────────────────────────────────┘
var projectEndpoint = builder.Configuration["AzureAI:ProjectEndpoint"]
    ?? Environment.GetEnvironmentVariable("AZURE_AI_PROJECT_ENDPOINT")
    ?? throw new InvalidOperationException(
        "Azure AI Project endpoint not configured. Set AzureAI:ProjectEndpoint in config or AZURE_AI_PROJECT_ENDPOINT env var.");

var modelDeployment = builder.Configuration["AzureAI:ModelDeployment"]
    ?? Environment.GetEnvironmentVariable("AZURE_AI_MODEL_DEPLOYMENT_NAME")
    ?? "gpt-4o-mini";

// ┌──────────────────────────────────────────────────────────────────────┐
// │ PATTERN 1: LOCAL AGENTS (MAF + Foundry model inference)             │
// │                                                                     │
// │ ChatClientAgent runs orchestration locally but sends model calls     │
// │ to Foundry via IChatClient (AzureOpenAIClient). This is required    │
// │ for MAF handoff workflows — MAF injects transfer_to_<agent> tools   │
// │ into each agent, which only works when agents run in-process.       │
// │                                                                     │
// │ The project endpoint includes the project path; we strip it here    │
// │ because AzureOpenAIClient needs the base Foundry host endpoint.     │
// └──────────────────────────────────────────────────────────────────────┘
var projectUri = new Uri(projectEndpoint);
var foundryEndpoint = new Uri($"{projectUri.Scheme}://{projectUri.Host}");

var chatClient = new AzureOpenAIClient(foundryEndpoint, new DefaultAzureCredential())
    .GetChatClient(modelDeployment)
    .AsIChatClient();

builder.Services.AddSingleton(chatClient);

// ┌──────────────────────────────────────────────────────────────────────┐
// │ PATTERN 2: FOUNDRY PERSISTENT AGENT (server-side state + RAG)       │
// │                                                                     │
// │ AIProjectClient provides access to Foundry's agent management,      │
// │ file upload, and vector store APIs. The audit agent uses these for   │
// │ built-in RAG (file search) and persistent conversation memory.      │
// │                                                                     │
// │ Unlike the local agents, this client uses the FULL project endpoint  │
// │ (including /api/projects/<name>) because AIProjectClient speaks      │
// │ the Foundry project API, not the raw OpenAI API.                    │
// └──────────────────────────────────────────────────────────────────────┘
var projectClient = new AIProjectClient(new Uri(projectEndpoint), new DefaultAzureCredential());
builder.Services.AddSingleton(projectClient);

// Register the claims knowledge base with processing guidelines
var guidelinesStore = new ClaimGuidelinesStore();
builder.Services.AddSingleton(guidelinesStore);

// Register the MAF workflow factory (local multi-agent orchestration)
builder.Services.AddSingleton(sp =>
    new ClaimsAgentFactory(
        sp.GetRequiredService<IChatClient>(),
        sp.GetRequiredService<ClaimGuidelinesStore>()));

// Register the Foundry audit agent (server-side persistent agent with file search)
builder.Services.AddSingleton(sp =>
    new ClaimsAuditAgent(
        sp.GetRequiredService<AIProjectClient>(),
        modelDeployment,
        sp.GetRequiredService<ILogger<ClaimsAuditAgent>>()));

builder.Services.AddSingleton(sp =>
{
    var factory = sp.GetRequiredService<ClaimsAgentFactory>();
    var workflow = factory.BuildClaimsWorkflowAsync().GetAwaiter().GetResult();
    var logger = sp.GetRequiredService<ILogger<ClaimsProcessingService>>();
    var auditAgent = sp.GetRequiredService<ClaimsAuditAgent>();
    return new ClaimsProcessingService(workflow, auditAgent, logger);
});

var app = builder.Build();

app.MapDefaultEndpoints();
app.UseHttpsRedirection();
app.MapClaimsEndpoints();

// Cleanup Foundry resources on shutdown
var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
lifetime.ApplicationStopping.Register(() =>
{
    var audit = app.Services.GetService<ClaimsAuditAgent>();
    audit?.DisposeAsync().AsTask().GetAwaiter().GetResult();
});

app.Run();
