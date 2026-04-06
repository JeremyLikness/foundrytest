using System.ComponentModel;
using ClaimsAgent.Api.Models;

namespace ClaimsAgent.Api.Tools;

/// <summary>
/// Simulated damage assessment and cost estimation tools.
/// </summary>
public static class AssessmentTools
{
    [Description("Estimate repair costs for vehicle damage based on the damage description.")]
    public static string EstimateVehicleRepair(
        [Description("Description of the vehicle damage")] string damageDescription)
    {
        // Simulated assessment logic
        var estimate = damageDescription.ToLowerInvariant() switch
        {
            var d when d.Contains("total") || d.Contains("totaled") =>
                "Vehicle appears to be a total loss. Estimated value: $15,000-$25,000 depending on make/model/year.",
            var d when d.Contains("collision") || d.Contains("crash") =>
                "Moderate collision damage. Estimated repair: $3,500-$7,000. Includes body work, paint, and potential frame alignment.",
            var d when d.Contains("windshield") || d.Contains("glass") =>
                "Glass damage. Estimated repair: $300-$800 for windshield replacement.",
            var d when d.Contains("fender") || d.Contains("bumper") || d.Contains("dent") =>
                "Minor body damage. Estimated repair: $800-$2,500. Includes dent repair and paint touch-up.",
            var d when d.Contains("hail") =>
                "Hail damage. Estimated repair: $1,500-$4,000 depending on severity. Paintless dent repair recommended.",
            _ => "Unable to provide automated estimate. Recommend in-person inspection. Typical range: $500-$10,000."
        };

        return estimate;
    }

    [Description("Estimate property damage costs based on the damage description.")]
    public static string EstimatePropertyDamage(
        [Description("Description of the property damage")] string damageDescription)
    {
        var estimate = damageDescription.ToLowerInvariant() switch
        {
            var d when d.Contains("fire") || d.Contains("burn") =>
                "Fire damage detected. Estimated restoration: $25,000-$150,000 depending on extent. Requires professional fire restoration assessment.",
            var d when d.Contains("flood") || d.Contains("water") =>
                "Water/flood damage. Estimated restoration: $10,000-$50,000. Includes water extraction, drying, mold remediation, and material replacement.",
            var d when d.Contains("roof") || d.Contains("storm") || d.Contains("wind") =>
                "Storm/wind damage. Estimated repair: $5,000-$20,000. Includes roof repair, siding, and potential structural assessment.",
            var d when d.Contains("theft") || d.Contains("burglary") || d.Contains("vandal") =>
                "Theft/vandalism damage. Estimated cost: $2,000-$15,000. Requires itemized loss report and police report.",
            var d when d.Contains("pipe") || d.Contains("plumbing") || d.Contains("leak") =>
                "Plumbing damage. Estimated repair: $3,000-$12,000. Includes pipe repair, water damage restoration, and potential mold treatment.",
            _ => "Unable to provide automated estimate. Recommend in-person inspection by licensed adjuster."
        };

        return estimate;
    }

    [Description("Check medical procedure costs and typical insurance coverage for a health claim.")]
    public static string CheckMedicalCoverage(
        [Description("Description of the medical treatment or procedure")] string treatmentDescription)
    {
        var coverage = treatmentDescription.ToLowerInvariant() switch
        {
            var d when d.Contains("surgery") || d.Contains("operation") =>
                "Surgical procedure. Typical cost: $10,000-$50,000. Usually covered at 80% after deductible for in-network providers. Pre-authorization may be required.",
            var d when d.Contains("emergency") || d.Contains("er ") || d.Contains("urgent") =>
                "Emergency care. Typical cost: $1,500-$5,000. Covered at standard rate; emergency exception applies for out-of-network. No pre-authorization needed.",
            var d when d.Contains("therapy") || d.Contains("rehabilitation") || d.Contains("physical") =>
                "Therapy/rehabilitation. Typical cost: $150-$300 per session. Usually covered with visit limits (e.g., 30 visits/year). Referral may be required.",
            var d when d.Contains("prescription") || d.Contains("medication") || d.Contains("drug") =>
                "Prescription medication. Coverage varies by formulary tier. Generic: $10-$30 copay, Brand: $50-$100 copay, Specialty: 20-30% coinsurance.",
            var d when d.Contains("dental") || d.Contains("teeth") || d.Contains("oral") =>
                "Dental procedure. Note: Check if dental coverage is included in health policy. Typical cost: $500-$5,000 depending on procedure.",
            _ => "Unable to provide automated coverage estimate. Recommend review by medical claims specialist for accurate benefit determination."
        };

        return coverage;
    }
}
