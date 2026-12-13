using DocuMind.Api.Api;
using DocuMind.Api.Configuration;
using DocuMind.Api.Data;
using DocuMind.Api.Infrastructure;
using DocuMind.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Connectors.Ollama;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("ConnectionStrings:DefaultConnection must be configured.");
}

var ollamaOptions = builder.Configuration.GetSection(OllamaOptions.SectionName).Get<OllamaOptions>() ?? new();
var ingestionOptions = builder.Configuration.GetSection(IngestionOptions.SectionName).Get<IngestionOptions>() ?? new();

builder.Services.AddOptions<OllamaOptions>()
    .Bind(builder.Configuration.GetSection(OllamaOptions.SectionName))
    .Validate(options => Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var baseUri)
        && baseUri.Scheme is "http" or "https", "Ollama:BaseUrl must be an absolute HTTP or HTTPS URL.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.ChatModel)
        && !string.IsNullOrWhiteSpace(options.EmbeddingModel), "Ollama model names must be configured.")
    .Validate(options => options.TimeoutSeconds > 0, "Ollama:TimeoutSeconds must be positive.")
    .Validate(options => options.EmbeddingDimensions == 768, "Ollama:EmbeddingDimensions must match the SQL vector(768) schema.")
    .ValidateOnStart();
builder.Services.AddOptions<IngestionOptions>()
    .Bind(builder.Configuration.GetSection(IngestionOptions.SectionName))
    .Validate(options => options.ChunkSize > 0 && options.Overlap >= 0 && options.Overlap < options.ChunkSize,
        "Ingestion chunk size must be positive and overlap must be smaller than the chunk size.")
    .Validate(options => options.TopK is > 0 and <= 20, "Ingestion:TopK must be between 1 and 20.")
    .Validate(options => options.MaxUploadBytes > 0 && options.MaxDocumentCharacters > 0,
        "Ingestion limits must be positive.")
    .Validate(options => options.MinimumSimilarity is >= 0 and <= 1,
        "Ingestion:MinimumSimilarity must be between 0 and 1.")
    .ValidateOnStart();

builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddSingleton<DatabaseInitializer>();
builder.Services.AddScoped<DocumentIngestionService>();
builder.Services.AddScoped<RagService>();

var ollamaHttpClient = new HttpClient
{
    BaseAddress = new Uri(ollamaOptions.BaseUrl, UriKind.Absolute),
    Timeout = TimeSpan.FromSeconds(ollamaOptions.TimeoutSeconds)
};
builder.Services.AddSingleton(ollamaHttpClient);

var kernelBuilder = builder.Services.AddKernel();
kernelBuilder.AddOllamaChatCompletion(ollamaOptions.ChatModel, httpClient: ollamaHttpClient);
builder.Services.AddOllamaEmbeddingGenerator(ollamaOptions.EmbeddingModel, httpClient: ollamaHttpClient);

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddPolicy("LocalAngular", policy =>
    policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod()));
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
    options.MultipartBodyLengthLimit = ingestionOptions.MaxUploadBytes + 1_048_576);
builder.WebHost.ConfigureKestrel(options =>
    options.Limits.MaxRequestBodySize = ingestionOptions.MaxUploadBytes + 1_048_576);

var app = builder.Build();
app.UseMiddleware<ApiExceptionMiddleware>();
app.UseCors("LocalAngular");
app.MapDocumentEndpoints();
app.MapRagEndpoints();
app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

app.Run();
