using DocuMind.Api.Contracts;
using DocuMind.Api.Services;

namespace DocuMind.Api.Api;

public static class RagEndpoints
{
    public static IEndpointRouteBuilder MapRagEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/rag-ask", async (
            AskRequest request,
            RagService ragService,
            CancellationToken cancellationToken) =>
        {
            var response = await ragService.AskAsync(request.Question, cancellationToken);
            return Results.Ok(response);
        });

        return endpoints;
    }
}
