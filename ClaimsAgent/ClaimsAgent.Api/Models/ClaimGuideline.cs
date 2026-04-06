using Microsoft.Extensions.VectorData;

namespace ClaimsAgent.Api.Models;

public class ClaimGuideline
{
    [VectorStoreKey]
    public required string Id { get; init; }

    [VectorStoreData(IsIndexed = true)]
    public required string Category { get; init; }

    [VectorStoreData(IsFullTextIndexed = true)]
    public required string Content { get; init; }

    [VectorStoreVector(384)]
    public ReadOnlyMemory<float>? Embedding { get; set; }
}
