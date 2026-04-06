using System.Text.Json.Serialization;
using ClaimsAgent.Api.Agents;

namespace ClaimsAgent.Api.Models;

public enum ClaimType
{
    Auto,
    Property,
    Health
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClaimStatus
{
    Submitted,
    UnderReview,
    Approved,
    Denied,
    NeedsMoreInfo
}

public record Claim
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public required ClaimType Type { get; init; }
    public required string PolicyNumber { get; init; }
    public required string Description { get; init; }
    public decimal? EstimatedAmount { get; init; }
    public DateTimeOffset IncidentDate { get; init; } = DateTimeOffset.UtcNow;
    public ClaimStatus Status { get; set; } = ClaimStatus.Submitted;
    public string? AgentNotes { get; set; }
}

public record Policy
{
    public required string PolicyNumber { get; init; }
    public required string HolderName { get; init; }
    public required ClaimType CoverageType { get; init; }
    public decimal CoverageLimit { get; init; }
    public decimal Deductible { get; init; }
    public bool IsActive { get; init; } = true;
    public DateTimeOffset ExpirationDate { get; init; }
}

public record ClaimSubmission
{
    public required string ClaimType { get; init; }
    public required string PolicyNumber { get; init; }
    public required string Description { get; init; }
    public decimal? EstimatedAmount { get; init; }
}

public record ClaimResult
{
    public required string ClaimId { get; init; }
    public required ClaimStatus Status { get; init; }
    public required string Summary { get; init; }
    public required string SpecialistAgent { get; init; }
    public string? Recommendation { get; init; }
    public AuditResult? Audit { get; set; }
}
