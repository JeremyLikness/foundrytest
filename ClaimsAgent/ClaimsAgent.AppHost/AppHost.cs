var builder = DistributedApplication.CreateBuilder(args);

// Wire up the Claims API project with Aspire orchestration.
// Configuration for Azure AI Foundry is passed via environment variables.
builder.AddProject<Projects.ClaimsAgent_Api>("claims-api")
    .WithExternalHttpEndpoints();

builder.Build().Run();
