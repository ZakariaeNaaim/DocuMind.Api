namespace DocuMind.Api.Services;

public static class TextChunker
{
    public static IReadOnlyList<string> ChunkText(string text, int chunkSize, int overlap)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkSize);
        if (overlap < 0 || overlap >= chunkSize)
        {
            throw new ArgumentOutOfRangeException(nameof(overlap), "Overlap must be non-negative and smaller than chunk size.");
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        var chunks = new List<string>();
        var start = 0;

        while (start < normalized.Length)
        {
            var end = Math.Min(start + chunkSize, normalized.Length);
            if (end < normalized.Length)
            {
                var searchLength = Math.Min(end - start, 120);
                var boundary = normalized.LastIndexOfAny(['\n', ' ', '.', '!', '?'], end - 1, searchLength);
                if (boundary > start)
                {
                    end = boundary + 1;
                }
            }

            var chunk = normalized[start..end].Trim();
            if (chunk.Length > 0)
            {
                chunks.Add(chunk);
            }

            if (end >= normalized.Length)
            {
                break;
            }

            start = Math.Max(end - overlap, start + 1);
        }

        return chunks;
    }
}
