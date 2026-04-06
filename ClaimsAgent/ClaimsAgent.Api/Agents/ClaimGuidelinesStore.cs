using ClaimsAgent.Api.Models;

namespace ClaimsAgent.Api.Agents;

/// <summary>
/// In-memory store seeded with insurance claim processing guidelines.
/// In production, this would back a MEVD vector store (e.g., Azure AI Search)
/// for semantic retrieval. The ClaimGuideline model demonstrates the MEVD schema.
/// </summary>
public class ClaimGuidelinesStore
{
    private readonly Dictionary<string, List<ClaimGuideline>> _guidelines = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;

    public Task InitializeAsync()
    {
        if (_initialized) return Task.CompletedTask;

        foreach (var guideline in GetSeedGuidelines())
        {
            if (!_guidelines.TryGetValue(guideline.Category, out var list))
            {
                list = [];
                _guidelines[guideline.Category] = list;
            }
            list.Add(guideline);
        }

        _initialized = true;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Returns all guidelines for a given claim category as formatted text.
    /// In production, this would use MEVD vector search for semantic retrieval.
    /// </summary>
    public Task<string> GetGuidelinesForCategory(string category)
    {
        if (_guidelines.TryGetValue(category, out var guidelines))
        {
            return Task.FromResult(string.Join("\n\n", guidelines.Select(g => g.Content)));
        }

        return Task.FromResult($"No specific guidelines found for category: {category}");
    }

    private static List<ClaimGuideline> GetSeedGuidelines() =>
    [
        new()
        {
            Id = "auto-general",
            Category = "Auto",
            Content = """
                AUTO CLAIMS PROCESSING GUIDELINES:
                1. Verify the policy is active and not expired before processing.
                2. Confirm the incident date falls within the policy coverage period.
                3. Check if the claimed amount exceeds the coverage limit.
                4. Deductible must be applied before calculating the payout.
                5. For claims over $10,000, require a professional damage assessment.
                6. Total loss is declared when repair costs exceed 75% of vehicle value.
                7. Rental car coverage: up to $40/day for max 30 days while vehicle is being repaired.
                """
        },
        new()
        {
            Id = "auto-fraud",
            Category = "Auto",
            Content = """
                AUTO CLAIMS FRAUD INDICATORS:
                - Multiple claims in a short period (3+ in 12 months).
                - Incident description inconsistent with damage pattern.
                - Claim filed immediately after policy activation or coverage increase.
                - Claimant reluctant to provide witness information.
                - Pre-existing damage claimed as new incident.
                If 2+ fraud indicators are present, escalate to the Special Investigations Unit.
                """
        },
        new()
        {
            Id = "property-general",
            Category = "Property",
            Content = """
                PROPERTY CLAIMS PROCESSING GUIDELINES:
                1. Verify policy is active and property address matches.
                2. Determine if the cause of loss is covered (check exclusions).
                3. Common exclusions: flood (requires separate policy), earthquake, normal wear/tear, neglect.
                4. For water damage: determine if cause is sudden (covered) or gradual (usually excluded).
                5. Require photos/documentation of damage before and after.
                6. For claims over $25,000, assign a field adjuster for in-person inspection.
                7. Emergency repairs to prevent further damage are covered up to $5,000 without pre-approval.
                """
        },
        new()
        {
            Id = "property-catastrophe",
            Category = "Property",
            Content = """
                CATASTROPHE CLAIMS PROCEDURES:
                - When a CAT event is declared, expedited processing applies.
                - Deductible may differ for named storms (percentage-based vs. fixed).
                - Temporary living expenses covered up to $300/day, max 60 days.
                - Coordinate with FEMA and state emergency declarations.
                - Prioritize claims by severity: life safety > structural damage > contents.
                """
        },
        new()
        {
            Id = "health-general",
            Category = "Health",
            Content = """
                HEALTH CLAIMS PROCESSING GUIDELINES:
                1. Verify member eligibility and enrollment status on the date of service.
                2. Check if the provider is in-network or out-of-network.
                3. In-network: covered at 80% after deductible. Out-of-network: 60% after deductible.
                4. Pre-authorization required for: elective surgery, advanced imaging (MRI/CT), specialty medications.
                5. Emergency services are always covered at in-network rates regardless of provider.
                6. Mental health parity: mental health benefits must equal medical benefits.
                7. Prescription drugs: check formulary tier for copay/coinsurance amounts.
                """
        },
        new()
        {
            Id = "health-appeals",
            Category = "Health",
            Content = """
                HEALTH CLAIMS DENIAL AND APPEALS:
                - If a claim is denied, member has 180 days to file an appeal.
                - First-level appeal: reviewed by a different claims examiner.
                - Second-level appeal: reviewed by medical director.
                - External review: member can request independent external review after exhausting internal appeals.
                - Common denial reasons: not medically necessary, out-of-network without authorization,
                  service not covered, pre-authorization not obtained.
                """
        }
    ];
}
