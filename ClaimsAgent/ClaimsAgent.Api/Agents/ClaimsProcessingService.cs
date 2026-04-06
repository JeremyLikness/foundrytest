using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ClaimsAgent.Api.Models;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;

namespace ClaimsAgent.Api.Agents;

/// <summary>
/// Service that processes insurance claims using the MAF multi-agent workflow.
/// </summary>
public class ClaimsProcessingService
{
    private readonly Workflow _workflow;
    private readonly ClaimsAuditAgent _auditAgent;
    private readonly ILogger<ClaimsProcessingService> _logger;
    private readonly ConcurrentDictionary<string, ClaimResult> _processedClaims = new();

    public ClaimsProcessingService(
        Workflow workflow,
        ClaimsAuditAgent auditAgent,
        ILogger<ClaimsProcessingService> logger)
    {
        _workflow = workflow;
        _auditAgent = auditAgent;
        _logger = logger;
    }

    public async Task<ClaimResult> ProcessClaimAsync(Claim claim)
    {
        _logger.LogInformation("═══ New claim {ClaimId} submitted: {ClaimType} for policy {PolicyNumber} ═══",
            claim.Id, claim.Type, claim.PolicyNumber);

        // Step 1: MAF handoff workflow (local agents, Foundry model inference)
        var (summary, specialistAgent) = await RunWorkflowAsync(claim);
        var status = DetermineStatus(summary);

        var result = new ClaimResult
        {
            ClaimId = claim.Id,
            Status = status,
            Summary = summary,
            SpecialistAgent = specialistAgent,
            Recommendation = ExtractRecommendation(summary)
        };

        // Step 2: Foundry persistent agent audit review (server-side state + file search)
        try
        {
            _logger.LogInformation("  → Sending to Foundry audit agent for compliance review...");
            result.Audit = await _auditAgent.ReviewClaimAsync(
                claim.Id,
                claim.Type.ToString(),
                claim.PolicyNumber,
                claim.Description,
                claim.EstimatedAmount,
                specialistAgent,
                summary,
                status.ToString());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "  ⚠ Audit agent review failed for claim {ClaimId}", claim.Id);
        }

        _logger.LogInformation("═══ Claim {ClaimId} completed: {Status} by {Agent}, audit: {Verdict} ═══",
            claim.Id, status, specialistAgent, result.Audit?.Verdict ?? "skipped");

        _processedClaims[claim.Id] = result;
        return result;
    }

    /// <summary>
    /// Streams workflow events as they happen — for the SSE endpoint.
    /// Yields structured events showing triage → specialist handoff in real time.
    /// </summary>
    public async IAsyncEnumerable<AgentStreamEvent> ProcessClaimStreamingAsync(
        Claim claim, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("═══ [STREAM] New claim {ClaimId}: {ClaimType} for {PolicyNumber} ═══",
            claim.Id, claim.Type, claim.PolicyNumber);

        yield return new AgentStreamEvent("claim_received", claim.Id,
            $"Claim {claim.Id} received — {claim.Type} claim for policy {claim.PolicyNumber}");

        var messages = new List<ChatMessage>
        {
            new(ChatRole.User, BuildClaimMessage(claim))
        };

        string? currentAgent = null;
        string? specialistAgent = null;
        var responseText = new System.Text.StringBuilder();

        await using StreamingRun run = await InProcessExecution.RunStreamingAsync(_workflow, messages);
        await run.TrySendMessageAsync(new TurnToken(emitEvents: true));

        await foreach (WorkflowEvent evt in run.WatchStreamAsync().WithCancellation(cancellationToken))
        {
            if (evt is AgentResponseUpdateEvent update)
            {
                // Detect agent handoff
                if (update.ExecutorId != currentAgent)
                {
                    currentAgent = update.ExecutorId;
                    var eventType = currentAgent == "ClaimsTriageAgent" ? "triage_start" : "specialist_start";

                    _logger.LogInformation("  → Agent handoff: {Agent} is now processing claim {ClaimId}",
                        currentAgent, claim.Id);

                    yield return new AgentStreamEvent(eventType, currentAgent,
                        $"Agent '{currentAgent}' is now processing the claim");
                }

                if (update.ExecutorId != "ClaimsTriageAgent")
                {
                    specialistAgent = update.ExecutorId;
                }

                var text = update.Data?.ToString() ?? "";
                responseText.Append(text);

                if (!string.IsNullOrEmpty(text))
                {
                    yield return new AgentStreamEvent("agent_response", currentAgent!, text);
                }
            }
        }

        var summary = responseText.ToString();
        var status = DetermineStatus(summary);

        var result = new ClaimResult
        {
            ClaimId = claim.Id,
            Status = status,
            Summary = summary,
            SpecialistAgent = specialistAgent ?? "Unknown",
            Recommendation = ExtractRecommendation(summary)
        };

        _processedClaims[claim.Id] = result;

        _logger.LogInformation("═══ [STREAM] Claim {ClaimId} completed: {Status} by {Agent} ═══",
            claim.Id, status, specialistAgent);

        yield return new AgentStreamEvent("claim_complete", claim.Id,
            JsonSerializer.Serialize(result));
    }

    private async Task<(string Summary, string Agent)> RunWorkflowAsync(Claim claim)
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.User, BuildClaimMessage(claim))
        };

        string? currentAgent = null;
        string? specialistAgent = null;
        var responseText = new System.Text.StringBuilder();

        await using StreamingRun run = await InProcessExecution.RunStreamingAsync(_workflow, messages);
        await run.TrySendMessageAsync(new TurnToken(emitEvents: true));

        await foreach (WorkflowEvent evt in run.WatchStreamAsync())
        {
            if (evt is AgentResponseUpdateEvent update)
            {
                if (update.ExecutorId != currentAgent)
                {
                    currentAgent = update.ExecutorId;
                    _logger.LogInformation("  → Agent handoff: {Agent} is now processing claim {ClaimId}",
                        currentAgent, claim.Id);
                }

                if (update.ExecutorId != "ClaimsTriageAgent")
                {
                    specialistAgent = update.ExecutorId;
                }

                responseText.Append(update.Data);
            }
        }

        return (responseText.ToString(), specialistAgent ?? "Unknown");
    }

    private static string BuildClaimMessage(Claim claim) => $"""
        NEW CLAIM SUBMISSION:
        Claim ID: {claim.Id}
        Type: {claim.Type}
        Policy Number: {claim.PolicyNumber}
        Incident Date: {claim.IncidentDate:yyyy-MM-dd}
        Estimated Amount: {(claim.EstimatedAmount.HasValue ? $"${claim.EstimatedAmount:N2}" : "Not provided")}
        Description: {claim.Description}
        
        Please triage this claim and route to the appropriate specialist for processing.
        """;

    public ClaimResult? GetResult(string claimId) =>
        _processedClaims.TryGetValue(claimId, out var result) ? result : null;

    public IReadOnlyDictionary<string, ClaimResult> GetAllResults() => _processedClaims;

    private static ClaimStatus DetermineStatus(string summary)
    {
        var lower = summary.ToLowerInvariant();
        if (lower.Contains("approve") || lower.Contains("approved"))
            return ClaimStatus.Approved;
        if (lower.Contains("deny") || lower.Contains("denied") || lower.Contains("not covered"))
            return ClaimStatus.Denied;
        if (lower.Contains("more info") || lower.Contains("additional information") || lower.Contains("documentation needed"))
            return ClaimStatus.NeedsMoreInfo;
        return ClaimStatus.UnderReview;
    }

    private static string? ExtractRecommendation(string summary)
    {
        var lines = summary.Split('\n');
        var recLine = lines.FirstOrDefault(l =>
            l.Contains("Recommendation", StringComparison.OrdinalIgnoreCase) ||
            l.Contains("recommend", StringComparison.OrdinalIgnoreCase));
        return recLine?.Trim();
    }
}

/// <summary>
/// Represents a streaming event from the agent workflow.
/// </summary>
public record AgentStreamEvent(string EventType, string Source, string Data);
