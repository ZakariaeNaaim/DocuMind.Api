namespace DocuMind.Api.Configuration;

public sealed class IngestionOptions
{
    public const string SectionName = "Ingestion";

    public int ChunkSize { get; set; } = 500;
    public int Overlap { get; set; } = 80;
    public int TopK { get; set; } = 5;
    public int MaxUploadBytes { get; set; } = 10 * 1024 * 1024;
    public int MaxDocumentCharacters { get; set; } = 1_000_000;
    public double MinimumSimilarity { get; set; } = 0.15;
}
