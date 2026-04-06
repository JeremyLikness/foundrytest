using System.Text.Json;
using ClaimsAgent.Api.Models;
using ClaimsAgent.Api.Agents;

namespace ClaimsAgent.Api.Endpoints;

public static class ClaimsEndpoints
{
    public static void MapClaimsEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/claims").WithTags("Claims");

        group.MapPost("/submit", async (ClaimSubmission submission, ClaimsProcessingService service) =>
        {
            if (!Enum.TryParse<ClaimType>(submission.ClaimType, ignoreCase: true, out var claimType))
            {
                return Results.BadRequest(new { error = $"Invalid claim type: '{submission.ClaimType}'. Must be Auto, Property, or Health." });
            }

            var claim = new Claim
            {
                Type = claimType,
                PolicyNumber = submission.PolicyNumber,
                Description = submission.Description,
                EstimatedAmount = submission.EstimatedAmount,
            };

            var result = await service.ProcessClaimAsync(claim);
            return Results.Ok(result);
        })
        .WithName("SubmitClaim")
        .WithDescription("Submit a new insurance claim for processing by the AI agent team");

        // Streaming SSE endpoint — shows agent handoffs and reasoning in real time
        group.MapPost("/stream", async (ClaimSubmission submission, ClaimsProcessingService service, HttpContext context) =>
        {
            if (!Enum.TryParse<ClaimType>(submission.ClaimType, ignoreCase: true, out var claimType))
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsJsonAsync(new { error = $"Invalid claim type: '{submission.ClaimType}'." });
                return;
            }

            var claim = new Claim
            {
                Type = claimType,
                PolicyNumber = submission.PolicyNumber,
                Description = submission.Description,
                EstimatedAmount = submission.EstimatedAmount,
            };

            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers.Connection = "keep-alive";

            await foreach (var evt in service.ProcessClaimStreamingAsync(claim, context.RequestAborted))
            {
                var json = JsonSerializer.Serialize(new { evt.EventType, evt.Source, evt.Data });
                await context.Response.WriteAsync($"event: {evt.EventType}\ndata: {json}\n\n", context.RequestAborted);
                await context.Response.Body.FlushAsync(context.RequestAborted);
            }
        })
        .WithName("StreamClaim")
        .WithDescription("Submit a claim and stream agent processing events via SSE");

        group.MapGet("/{claimId}", (string claimId, ClaimsProcessingService service) =>
        {
            var result = service.GetResult(claimId);
            return result is not null ? Results.Ok(result) : Results.NotFound(new { error = $"Claim '{claimId}' not found." });
        })
        .WithName("GetClaimResult")
        .WithDescription("Get the processing result for a specific claim");

        group.MapGet("/", (ClaimsProcessingService service) =>
        {
            return Results.Ok(service.GetAllResults());
        })
        .WithName("GetAllClaims")
        .WithDescription("Get all processed claims and their results");

        group.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTimeOffset.UtcNow }))
        .WithName("ClaimsHealth")
        .WithDescription("Health check for the claims processing service");
    }
}
