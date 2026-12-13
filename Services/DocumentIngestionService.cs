using DocuMind.Api.Configuration;
using DocuMind.Api.Contracts;
using DocuMind.Api.Data;
using DocuMind.Api.Domain;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;

namespace DocuMind.Api.Services;

public sealed class DocumentIngestionService(
    AppDbContext db,
    DatabaseInitializer databaseInitializer,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IOptions<IngestionOptions> options,
    ILogger<DocumentIngestionService> logger)
{
    private static readonly HashSet<string> SupportedExtensions = [".pdf", ".txt", ".md"];

    public async Task<DocumentIngestedDto> AddTextAsync(
        AddDocumentRequest request,
        CancellationToken cancellationToken)
    {
        ValidateRequest(request);
        return await IngestAsync(request.Title, request.Content, cancellationToken);
    }

    public async Task<DocumentIngestedDto> AddFileAsync(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            throw new RequestValidationException("Choose a non-empty PDF, TXT, or MD file.");
        }

        if (file.Length > options.Value.MaxUploadBytes)
        {
            throw new PayloadTooLargeException($"Files must be {options.Value.MaxUploadBytes / 1024 / 1024} MB or smaller.");
        }

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!SupportedExtensions.Contains(extension))
        {
            throw new RequestValidationException("Only .pdf, .txt, and .md files are supported.");
        }

        var title = Path.GetFileName(file.FileName).Trim();
        if (title.Length is 0 or > 300)
        {
            throw new RequestValidationException("The file name must be between 1 and 300 characters.");
        }

        string text;
        await using var stream = file.OpenReadStream();
        if (extension is ".txt" or ".md")
        {
            using var reader = new StreamReader(stream);
            text = await reader.ReadToEndAsync(cancellationToken);
        }
        else
        {
            try
            {
                using var pdf = PdfDocument.Open(stream);
                var extracted = new System.Text.StringBuilder();
                foreach (var page in pdf.GetPages())
                {
                    extracted.AppendLine(page.Text);
                    if (extracted.Length > options.Value.MaxDocumentCharacters)
                    {
                        throw new RequestValidationException(
                            $"Extracted document text exceeds the {options.Value.MaxDocumentCharacters:N0}-character limit.");
                    }
                }

                text = extracted.ToString();
            }
            catch (PdfDocumentFormatException exception)
            {
                throw new RequestValidationException("The uploaded PDF could not be read.", exception);
            }
        }

        return await IngestAsync(title, text, cancellationToken);
    }

    private async Task<DocumentIngestedDto> IngestAsync(
        string title,
        string content,
        CancellationToken cancellationToken)
    {
        title = title.Trim();
        if (title.Length is 0 or > 300)
        {
            throw new RequestValidationException("Title must be between 1 and 300 characters.");
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            throw new RequestValidationException("Document content cannot be empty.");
        }

        if (content.Length > options.Value.MaxDocumentCharacters)
        {
            throw new PayloadTooLargeException(
                $"Document text exceeds the {options.Value.MaxDocumentCharacters:N0}-character limit.");
        }

        var chunks = TextChunker.ChunkText(content, options.Value.ChunkSize, options.Value.Overlap);
        if (chunks.Count == 0)
        {
            throw new RequestValidationException("No readable text was found in the document.");
        }

        var vectors = new List<SqlVector<float>>(chunks.Count);
        foreach (var chunk in chunks)
        {
            var vector = await embeddingGenerator.GenerateVectorAsync(chunk, cancellationToken: cancellationToken);
            if (vector.Length != 768)
            {
                throw new UpstreamServiceException(
                    $"The embedding model returned {vector.Length} dimensions; the configured SQL vector requires 768.");
            }

            vectors.Add(new SqlVector<float>(vector.ToArray()));
        }

        await databaseInitializer.EnsureCreatedAsync(db, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var existing = await db.DocumentChunks.Where(chunk => chunk.SourceTitle == title).ToListAsync(cancellationToken);
        if (existing.Count > 0)
        {
            db.DocumentChunks.RemoveRange(existing);
            await db.SaveChangesAsync(cancellationToken);
        }

        var createdAt = DateTime.UtcNow;
        for (var index = 0; index < chunks.Count; index++)
        {
            db.DocumentChunks.Add(new DocumentChunk
            {
                SourceTitle = title,
                ChunkIndex = index,
                Content = chunks[index],
                CreatedAt = createdAt,
                Embedding = vectors[index]
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("Ingested {ChunkCount} chunks from {SourceTitle}", chunks.Count, title);
        return new DocumentIngestedDto(title, chunks.Count);
    }

    private static void ValidateRequest(AddDocumentRequest request)
    {
        var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        var context = new System.ComponentModel.DataAnnotations.ValidationContext(request);
        if (System.ComponentModel.DataAnnotations.Validator.TryValidateObject(request, context, results, validateAllProperties: true))
        {
            return;
        }

        var errors = results
            .SelectMany(result => result.MemberNames.DefaultIfEmpty(string.Empty)
                .Select(member => new { Member = member, Message = result.ErrorMessage ?? "Invalid value." }))
            .GroupBy(error => error.Member)
            .ToDictionary(group => group.Key, group => group.Select(error => error.Message).ToArray());
        throw new RequestValidationException(errors);
    }
}
