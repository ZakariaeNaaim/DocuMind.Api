using Microsoft.Data.SqlTypes;

namespace DocuMind.Api.Domain;

public sealed class DocumentChunk
{
    public int Id { get; set; }
    public string SourceTitle { get; set; } = string.Empty;
    public int ChunkIndex { get; set; }
    public string Content { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public SqlVector<float> Embedding { get; set; }
}
