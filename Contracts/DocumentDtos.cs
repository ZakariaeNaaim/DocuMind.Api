using System.ComponentModel.DataAnnotations;

namespace DocuMind.Api.Contracts;

public sealed record AddDocumentRequest(
    [property: Required, StringLength(300, MinimumLength = 1)] string Title,
    [property: Required, StringLength(1_000_000, MinimumLength = 1)] string Content);

public sealed record AskRequest(
    [property: Required, StringLength(2_000, MinimumLength = 1)] string Question);

public sealed record DocumentSummaryDto(string SourceTitle, int ChunkCount, DateTime CreatedAt);

public sealed record DocumentIngestedDto(string SourceTitle, int ChunksSaved);

public sealed record SourceCitationDto(
    string SourceTitle,
    int ChunkIndex,
    string Content,
    double Distance,
    double Similarity);

public sealed record RagResponseDto(string Answer, IReadOnlyList<SourceCitationDto> Sources);
