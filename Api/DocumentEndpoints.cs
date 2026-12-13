using DocuMind.Api.Contracts;
using DocuMind.Api.Data;
using DocuMind.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DocuMind.Api.Api;

public static class DocumentEndpoints
{
    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/documents", async (
            AddDocumentRequest request,
            DocumentIngestionService ingestion,
            CancellationToken cancellationToken) =>
        {
            var result = await ingestion.AddTextAsync(request, cancellationToken);
            return Results.Created("/api/documents", result);
        });

        endpoints.MapPost("/api/documents/upload", async (
            IFormFile? file,
            DocumentIngestionService ingestion,
            CancellationToken cancellationToken) =>
        {
            var result = await ingestion.AddFileAsync(file, cancellationToken);
            return Results.Created("/api/documents", result);
        }).DisableAntiforgery();

        endpoints.MapGet("/api/documents", async (
            AppDbContext db,
            DatabaseInitializer initializer,
            CancellationToken cancellationToken) =>
        {
            await initializer.EnsureCreatedAsync(db, cancellationToken);
            var documents = await db.DocumentChunks
                .AsNoTracking()
                .GroupBy(chunk => chunk.SourceTitle)
                .Select(group => new DocumentSummaryDto(
                    group.Key,
                    group.Count(),
                    group.Max(chunk => chunk.CreatedAt)))
                .OrderByDescending(document => document.CreatedAt)
                .ToListAsync(cancellationToken);

            return Results.Ok(documents);
        });

        endpoints.MapDelete("/api/documents/{**sourceTitle}", async (
            string sourceTitle,
            AppDbContext db,
            DatabaseInitializer initializer,
            ILoggerFactory loggerFactory,
            CancellationToken cancellationToken) =>
        {
            await initializer.EnsureCreatedAsync(db, cancellationToken);
            var chunks = await db.DocumentChunks
                .Where(chunk => chunk.SourceTitle == sourceTitle)
                .ToListAsync(cancellationToken);
            if (chunks.Count == 0)
            {
                return Results.NotFound();
            }

            db.DocumentChunks.RemoveRange(chunks);
            await db.SaveChangesAsync(cancellationToken);
            loggerFactory.CreateLogger("DocumentEndpoints").LogInformation(
                "Deleted {ChunkCount} chunks from {SourceTitle}", chunks.Count, sourceTitle);
            return Results.NoContent();
        });

        return endpoints;
    }
}
