using System.ComponentModel;
using ClaimsAgent.Api.Models;

namespace ClaimsAgent.Api.Tools;

/// <summary>
/// Simulated policy lookup and claim history tools for agent function calling.
/// </summary>
public static class PolicyTools
{
    private static readonly List<Policy> Policies =
    [
        new()
        {
            PolicyNumber = "AUTO-001",
            HolderName = "Alice Johnson",
            CoverageType = ClaimType.Auto,
            CoverageLimit = 50_000m,
            Deductible = 500m,
            IsActive = true,
            ExpirationDate = DateTimeOffset.UtcNow.AddYears(1)
        },
        new()
        {
            PolicyNumber = "AUTO-002",
            HolderName = "Bob Smith",
            CoverageType = ClaimType.Auto,
            CoverageLimit = 75_000m,
            Deductible = 1_000m,
            IsActive = true,
            ExpirationDate = DateTimeOffset.UtcNow.AddMonths(6)
        },
        new()
        {
            PolicyNumber = "PROP-001",
            HolderName = "Carol Davis",
            CoverageType = ClaimType.Property,
            CoverageLimit = 300_000m,
            Deductible = 2_500m,
            IsActive = true,
            ExpirationDate = DateTimeOffset.UtcNow.AddYears(2)
        },
        new()
        {
            PolicyNumber = "PROP-002",
            HolderName = "Dan Wilson",
            CoverageType = ClaimType.Property,
            CoverageLimit = 500_000m,
            Deductible = 5_000m,
            IsActive = false,
            ExpirationDate = DateTimeOffset.UtcNow.AddDays(-30)
        },
        new()
        {
            PolicyNumber = "HEALTH-001",
            HolderName = "Eve Martinez",
            CoverageType = ClaimType.Health,
            CoverageLimit = 100_000m,
            Deductible = 250m,
            IsActive = true,
            ExpirationDate = DateTimeOffset.UtcNow.AddYears(1)
        },
        new()
        {
            PolicyNumber = "HEALTH-002",
            HolderName = "Frank Lee",
            CoverageType = ClaimType.Health,
            CoverageLimit = 200_000m,
            Deductible = 500m,
            IsActive = true,
            ExpirationDate = DateTimeOffset.UtcNow.AddMonths(9)
        }
    ];

    [Description("Look up an insurance policy by its policy number. Returns policy details including coverage limits, deductible, and status.")]
    public static string LookupPolicy(
        [Description("The policy number to look up (e.g., AUTO-001, PROP-001, HEALTH-001)")] string policyNumber)
    {
        var policy = Policies.FirstOrDefault(p =>
            p.PolicyNumber.Equals(policyNumber, StringComparison.OrdinalIgnoreCase));

        if (policy is null)
            return $"No policy found with number '{policyNumber}'.";

        return $"""
            Policy: {policy.PolicyNumber}
            Holder: {policy.HolderName}
            Coverage Type: {policy.CoverageType}
            Coverage Limit: ${policy.CoverageLimit:N2}
            Deductible: ${policy.Deductible:N2}
            Status: {(policy.IsActive ? "Active" : "Inactive/Expired")}
            Expiration: {policy.ExpirationDate:yyyy-MM-dd}
            """;
    }

    [Description("Check the claim history for a given policy number. Returns previous claims if any.")]
    public static string GetClaimHistory(
        [Description("The policy number to check history for")] string policyNumber)
    {
        // Simulated claim history
        var history = policyNumber.ToUpperInvariant() switch
        {
            "AUTO-001" => "1 previous claim: Minor fender bender on 2025-03-15, settled for $2,300.",
            "PROP-001" => "No previous claims on this policy.",
            "HEALTH-001" => "2 previous claims: Routine surgery 2025-01-10 ($8,500), ER visit 2025-06-22 ($3,200). Both approved.",
            _ => "No claim history found for this policy."
        };

        return history;
    }
}
