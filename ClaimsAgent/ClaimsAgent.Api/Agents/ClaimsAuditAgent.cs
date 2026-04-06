using Azure.AI.Projects;
using Azure.AI.Projects.Agents;
using Azure.AI.Extensions.OpenAI;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Foundry;
using OpenAI.Files;
using OpenAI.Responses;
using OpenAI.VectorStores;

namespace ClaimsAgent.Api.Agents;

/// <summary>
/// A Foundry persistent agent that provides compliance audit reviews for processed claims.
///
/// WHY FOUNDRY AGENTS (vs. building it ourselves with ChatClientAgent):
///
///   1. PERSISTENT MEMORY (zero code):
///      The agent session lives server-side. It remembers ALL past reviews without us
///      managing a List of ChatMessage, serializing to a database, or handling restarts.
///      With ChatClientAgent, we'd need ~30 lines of persistence code + a database.
///
///   2. BUILT-IN FILE SEARCH / RAG (zero code):
///      We upload the claims guidelines file, Foundry creates a vector store, chunks it,
///      embeds it, and the agent searches it automatically. With ChatClientAgent, we'd
///      need to build the entire RAG pipeline: chunking, embedding, vector store, retrieval,
///      prompt augmentation — easily 100+ lines of code and an embedding model deployment.
///
///   3. CENTRALLY MANAGED:
///      The agent definition lives in Azure AI Foundry, versioned and auditable.
///      Multiple apps can share the same agent. With ChatClientAgent, the agent
///      definition is compiled into the app binary.
///
/// WHEN NOT TO USE FOUNDRY AGENTS:
///   - Multi-agent handoff workflows (MAF can't inject tools into remote agents)
///   - When you need local debugging with breakpoints on agent logic
///   - When you need sub-second latency (server roundtrip adds overhead)
/// </summary>
public class ClaimsAuditAgent : IAsyncDisposable
{
    private readonly AIProjectClient _projectClient;
    private readonly string _modelDeployment;
    private readonly ILogger<ClaimsAuditAgent> _logger;
    private const string AgentName = "ClaimsAuditReviewer";

    private FoundryAgent? _agent;
    private AgentSession? _session;
    private string? _vectorStoreId;
    private string? _uploadedFileId;

    public ClaimsAuditAgent(
        AIProjectClient projectClient,
        string modelDeployment,
        ILogger<ClaimsAuditAgent> logger)
    {
        _projectClient = projectClient;
        _modelDeployment = modelDeployment;
        _logger = logger;
    }

    /// <summary>
    /// Initializes the Foundry persistent agent with file search over claims guidelines.
    /// Compare this to building RAG yourself:
    ///   - Foundry: upload file → create vector store → done (5 lines)
    ///   - DIY: chunk text → deploy embedding model → generate embeddings → store in vector DB
    ///          → query at inference time → inject into prompt (~100+ lines)
    /// </summary>
    public async Task InitializeAsync()
    {
        if (_agent is not null) return;

        _logger.LogInformation("Initializing Foundry audit agent with file search...");

        // Step 1: Upload the claims guidelines as a file.
        // Foundry handles chunking and embedding automatically — no embedding model needed.
        var guidelinesContent = GetGuidelinesDocument();
        var tempPath = Path.GetTempFileName();
        await File.WriteAllTextAsync(tempPath, guidelinesContent);

        try
        {
            var fileClient = _projectClient.ProjectOpenAIClient.GetOpenAIFileClient();
            var uploadedFile = await fileClient.UploadFileAsync(tempPath, FileUploadPurpose.Assistants);
            _uploadedFileId = uploadedFile.Value.Id;

            _logger.LogInformation("  → Uploaded guidelines file: {FileId}", _uploadedFileId);

            // Step 2: Create a vector store from the uploaded file.
            // Foundry indexes the content automatically — no vector DB setup needed.
            var vectorStoreClient = _projectClient.ProjectOpenAIClient.GetVectorStoreClient();
            var vectorStore = await vectorStoreClient.CreateVectorStoreAsync(new VectorStoreCreationOptions
            {
                Name = "ClaimsGuidelinesStore",
                FileIds = { _uploadedFileId }
            });
            _vectorStoreId = vectorStore.Value.Id;

            _logger.LogInformation("  → Created vector store: {VectorStoreId}", _vectorStoreId);

            // Step 3: Create the agent with file search enabled.
            // The agent can now search the guidelines automatically during inference.
            // No retrieval code, no prompt augmentation — the tool handles it.
            var agentVersion = await _projectClient.AgentAdministrationClient.CreateAgentVersionAsync(
                AgentName,
                new ProjectsAgentVersionCreationOptions(
                    new DeclarativeAgentDefinition(model: _modelDeployment)
                    {
                        Instructions = """
                            You are a senior insurance claims compliance auditor. Your job is to review
                            claim processing decisions made by specialist agents and flag potential issues.

                            You have access to the company's claims processing guidelines via file search.
                            ALWAYS search the guidelines to verify that decisions comply with policy.

                            For each claim review, evaluate:
                            1. COMPLIANCE: Was the decision consistent with the guidelines? Cite specific
                               guideline sections.
                            2. FRAUD INDICATORS: Are there any red flags? Check the fraud indicators in
                               the guidelines.
                            3. ACCURACY: Does the coverage calculation look correct (deductible applied,
                               limits respected, correct coverage percentages)?
                            4. RISK ASSESSMENT: Rate the claim risk as LOW / MEDIUM / HIGH.

                            You have memory of ALL previous reviews in this session. Use this to:
                            - Spot patterns across multiple claims (same policy, repeated claims)
                            - Flag if the same policyholder has submitted multiple claims recently
                            - Identify systemic issues in how specialists are processing claims

                            Provide a concise audit report with a PASS / FLAG / FAIL verdict.
                            """,
                        Tools = { ResponseTool.CreateFileSearchTool(vectorStoreIds: [_vectorStoreId]) }
                    }));

            _agent = _projectClient.AsAIAgent(agentVersion);

            // Step 4: Create a persistent session.
            // This is the key: the session state lives on the server.
            // The agent accumulates knowledge about all claims it reviews.
            // If the app restarts, we can retrieve the same session.
            _session = await _agent.CreateSessionAsync();

            _logger.LogInformation("  → Audit agent ready with persistent session");
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    /// <summary>
    /// Reviews a processed claim. The agent:
    /// 1. Searches the guidelines file automatically (Foundry file search)
    /// 2. Remembers all prior reviews (Foundry persistent session)
    /// 3. Returns a compliance verdict
    /// </summary>
    public async Task<AuditResult> ReviewClaimAsync(
        string claimId,
        string claimType,
        string policyNumber,
        string description,
        decimal? estimatedAmount,
        string specialistAgent,
        string specialistSummary,
        string status)
    {
        await InitializeAsync();

        _logger.LogInformation("  ⮕ Audit agent reviewing claim {ClaimId}...", claimId);

        var reviewRequest = $"""
            AUDIT REVIEW REQUEST — Claim {claimId}
            ────────────────────────────────────
            Claim Type: {claimType}
            Policy Number: {policyNumber}
            Description: {description}
            Estimated Amount: {(estimatedAmount.HasValue ? $"${estimatedAmount:N2}" : "Not provided")}
            Processed By: {specialistAgent}
            Decision: {status}

            SPECIALIST ASSESSMENT:
            {specialistSummary}
            ────────────────────────────────────
            Search the claims guidelines to verify compliance. If you've reviewed prior claims
            for this policy or similar patterns, reference them.
            """;

        var agentResponse = await _agent!.RunAsync(reviewRequest, _session!);
        var response = agentResponse.ToString();

        var verdict = DetermineVerdict(response);

        _logger.LogInformation("  ⮕ Audit verdict for {ClaimId}: {Verdict}", claimId, verdict);

        return new AuditResult
        {
            ClaimId = claimId,
            Verdict = verdict,
            AuditReport = response,
            ReviewedAt = DateTimeOffset.UtcNow
        };
    }

    private static string DetermineVerdict(string report)
    {
        var lower = report.ToLowerInvariant();
        if (lower.Contains("fail"))
            return "FAIL";
        if (lower.Contains("flag"))
            return "FLAG";
        return "PASS";
    }

    /// <summary>
    /// The claims guidelines document that gets uploaded to Foundry for automatic RAG.
    /// In production, this would be a real PDF/document uploaded from storage.
    /// </summary>
    private static string GetGuidelinesDocument() => """
        INSURANCE CLAIMS PROCESSING GUIDELINES
        ======================================

        AUTO CLAIMS PROCESSING:
        1. Verify the policy is active and not expired before processing.
        2. Confirm the incident date falls within the policy coverage period.
        3. Check if the claimed amount exceeds the coverage limit.
        4. Deductible must be applied before calculating the payout.
        5. For claims over $10,000, require a professional damage assessment.
        6. Total loss is declared when repair costs exceed 75% of vehicle value.
        7. Rental car coverage: up to $40/day for max 30 days while vehicle is being repaired.

        AUTO CLAIMS FRAUD INDICATORS:
        - Multiple claims in a short period (3+ in 12 months).
        - Incident description inconsistent with damage pattern.
        - Claim filed immediately after policy activation or coverage increase.
        - Claimant reluctant to provide witness information.
        - Pre-existing damage claimed as new incident.
        If 2+ fraud indicators are present, escalate to the Special Investigations Unit.

        PROPERTY CLAIMS PROCESSING:
        1. Verify policy is active and property address matches.
        2. Determine if the cause of loss is covered (check exclusions).
        3. Common exclusions: flood (requires separate policy), earthquake, normal wear/tear, neglect.
        4. For water damage: determine if cause is sudden (covered) or gradual (usually excluded).
        5. Require photos/documentation of damage before and after.
        6. For claims over $25,000, assign a field adjuster for in-person inspection.
        7. Emergency repairs to prevent further damage are covered up to $5,000 without pre-approval.

        CATASTROPHE CLAIMS PROCEDURES:
        - When a CAT event is declared, expedited processing applies.
        - Deductible may differ for named storms (percentage-based vs. fixed).
        - Temporary living expenses covered up to $300/day, max 60 days.
        - Coordinate with FEMA and state emergency declarations.
        - Prioritize claims by severity: life safety > structural damage > contents.

        HEALTH CLAIMS PROCESSING:
        1. Verify member eligibility and enrollment status on the date of service.
        2. Check if the provider is in-network or out-of-network.
        3. In-network: covered at 80% after deductible. Out-of-network: 60% after deductible.
        4. Pre-authorization required for: elective surgery, advanced imaging (MRI/CT), specialty medications.
        5. Emergency services are always covered at in-network rates regardless of provider.
        6. Mental health parity: mental health benefits must equal medical benefits.
        7. Prescription drugs: check formulary tier for copay/coinsurance amounts.

        HEALTH CLAIMS DENIAL AND APPEALS:
        - If a claim is denied, member has 180 days to file an appeal.
        - First-level appeal: reviewed by a different claims examiner.
        - Second-level appeal: reviewed by medical director.
        - External review available after exhausting internal appeals.
        - Common denial reasons: not medically necessary, out-of-network without authorization,
          service not covered, pre-authorization not obtained.
        """;

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_agent is not null)
                await _projectClient.AgentAdministrationClient.DeleteAgentAsync(AgentName);

            if (_vectorStoreId is not null)
                await _projectClient.ProjectOpenAIClient.GetVectorStoreClient()
                    .DeleteVectorStoreAsync(_vectorStoreId);

            if (_uploadedFileId is not null)
                await _projectClient.ProjectOpenAIClient.GetOpenAIFileClient()
                    .DeleteFileAsync(_uploadedFileId);
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}

public record AuditResult
{
    public required string ClaimId { get; init; }
    public required string Verdict { get; init; }
    public required string AuditReport { get; init; }
    public required DateTimeOffset ReviewedAt { get; init; }
}
