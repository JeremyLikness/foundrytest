using Azure.AI.OpenAI;
using Azure.AI.Projects;
using Azure.Identity;
using ClaimsAgent.Api.Tools;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;

namespace ClaimsAgent.Api.Agents;

/// <summary>
/// Factory for creating agents backed by Foundry model inference and the claims processing workflow.
/// Uses ChatClientAgent (local orchestration) with IChatClient from Foundry (remote inference).
/// This allows MAF to inject handoff tools while model calls go through Azure AI Foundry.
/// </summary>
public class ClaimsAgentFactory
{
    private readonly IChatClient _chatClient;
    private readonly ClaimGuidelinesStore _guidelinesStore;

    public ClaimsAgentFactory(
        IChatClient chatClient,
        ClaimGuidelinesStore guidelinesStore)
    {
        _chatClient = chatClient;
        _guidelinesStore = guidelinesStore;
    }

    /// <summary>
    /// Builds the full claims processing workflow using MAF handoff pattern.
    /// A triage agent routes claims to specialist agents (auto, property, health).
    /// Model inference is handled by Azure AI Foundry; orchestration by MAF locally.
    /// </summary>
    public async Task<Workflow> BuildClaimsWorkflowAsync()
    {
        await _guidelinesStore.InitializeAsync();

        // Get an IChatClient backed by Foundry model inference
        var chatClient = _chatClient;

        var autoGuidelines = await _guidelinesStore.GetGuidelinesForCategory("Auto");
        var propertyGuidelines = await _guidelinesStore.GetGuidelinesForCategory("Property");
        var healthGuidelines = await _guidelinesStore.GetGuidelinesForCategory("Health");

        // Create specialist agents as ChatClientAgents (local orchestration, Foundry inference)
        // with domain-specific tools for function calling
        var autoAgent = new ChatClientAgent(
            chatClient,
            $"""
            You are an auto insurance claims specialist. Analyze vehicle damage claims, assess repair costs,
            and make coverage recommendations.

            Use the available tools to:
            - Look up the policy details for the claim
            - Check claim history for the policy
            - Estimate vehicle repair costs

            Always verify the policy is active before processing. Apply the deductible to your final recommendation.
            
            GUIDELINES:
            {autoGuidelines}

            Respond with a structured assessment including:
            1. Policy verification status
            2. Damage assessment summary
            3. Estimated cost and coverage calculation
            4. Recommendation (approve/deny/needs more info)
            """,
            "AutoClaimsSpecialist",
            "Specialist agent for auto/vehicle insurance claims — accidents, collision, theft, hail, windshield damage",
            tools: [
                AIFunctionFactory.Create(PolicyTools.LookupPolicy),
                AIFunctionFactory.Create(PolicyTools.GetClaimHistory),
                AIFunctionFactory.Create(AssessmentTools.EstimateVehicleRepair)
            ]);

        var propertyAgent = new ChatClientAgent(
            chatClient,
            $"""
            You are a property insurance claims specialist. Analyze property damage claims, assess restoration costs,
            and make coverage recommendations.

            Use the available tools to:
            - Look up the policy details for the claim
            - Check claim history for the policy
            - Estimate property damage restoration costs

            Always check for coverage exclusions (flood, earthquake, normal wear/tear).
            
            GUIDELINES:
            {propertyGuidelines}

            Respond with a structured assessment including:
            1. Policy verification status
            2. Coverage applicability (is this cause of loss covered?)
            3. Damage assessment summary
            4. Estimated cost and coverage calculation
            5. Recommendation (approve/deny/needs more info)
            """,
            "PropertyClaimsSpecialist",
            "Specialist agent for property insurance claims — home damage, fire, flood, storm, theft, vandalism",
            tools: [
                AIFunctionFactory.Create(PolicyTools.LookupPolicy),
                AIFunctionFactory.Create(PolicyTools.GetClaimHistory),
                AIFunctionFactory.Create(AssessmentTools.EstimatePropertyDamage)
            ]);

        var healthAgent = new ChatClientAgent(
            chatClient,
            $"""
            You are a health insurance claims specialist. Analyze medical claims, verify coverage,
            and make benefit determination recommendations.

            Use the available tools to:
            - Look up the policy/member details
            - Check claim history for the member
            - Check medical procedure coverage and typical costs

            Always verify member eligibility and check if pre-authorization was required.
            
            GUIDELINES:
            {healthGuidelines}

            Respond with a structured assessment including:
            1. Member eligibility verification
            2. Provider network status (in-network vs out-of-network)
            3. Pre-authorization status if applicable
            4. Benefit calculation (covered amount, member responsibility)
            5. Recommendation (approve/deny/needs more info)
            """,
            "HealthClaimsSpecialist",
            "Specialist agent for health/medical insurance claims — hospital visits, surgery, prescriptions, therapy",
            tools: [
                AIFunctionFactory.Create(PolicyTools.LookupPolicy),
                AIFunctionFactory.Create(PolicyTools.GetClaimHistory),
                AIFunctionFactory.Create(AssessmentTools.CheckMedicalCoverage)
            ]);

        // Triage agent — classifies and hands off to specialists
        var triageAgent = new ChatClientAgent(
            chatClient,
            """
            You are the claims triage agent. Your job is to classify incoming insurance claims 
            and route them to the appropriate specialist agent using the handoff tools.

            Analyze the claim description and determine the type:
            - AUTO claims: vehicle accidents, collision, theft, hail damage, windshield
            - PROPERTY claims: home damage, fire, flood, storm, theft, vandalism
            - HEALTH claims: medical procedures, hospital visits, prescriptions, therapy

            ALWAYS use the transfer tool to hand off to the correct specialist.
            Do NOT try to process claims yourself.
            """,
            "ClaimsTriageAgent",
            "Triage agent that classifies claims and routes to the appropriate specialist");

        // Build the handoff workflow — MAF injects transfer_to_<agent> tools automatically
        var workflow = AgentWorkflowBuilder.CreateHandoffBuilderWith(triageAgent)
            .WithHandoffs(triageAgent, [autoAgent, propertyAgent, healthAgent])
            .Build();

        return workflow;
    }
}
