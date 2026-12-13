using DocuMind.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using System.Text.Json;
using UglyToad.PdfPig.Core;

namespace DocuMind.Api.Infrastructure;

public sealed class ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
{
    private static readonly JsonSerializerOptions ProblemJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception exception) when (!context.RequestAborted.IsCancellationRequested)
        {
            var (status, title, detail) = MapException(exception);
            if (status >= StatusCodes.Status500InternalServerError)
            {
                logger.LogError(exception, "Request {Method} {Path} failed with status {StatusCode}",
                    context.Request.Method, context.Request.Path, status);
            }
            else
            {
                logger.LogWarning("Request {Method} {Path} rejected: {Detail}",
                    context.Request.Method, context.Request.Path, detail);
            }

            context.Response.Clear();
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/problem+json";

            ProblemDetails problem = exception is RequestValidationException validation && validation.Errors is not null
                ? new ValidationProblemDetails(validation.Errors)
                : new ProblemDetails();
            problem.Status = status;
            problem.Title = title;
            problem.Detail = status == StatusCodes.Status500InternalServerError
                ? "The request could not be completed. Check the API logs for details."
                : detail;
            problem.Instance = context.Request.Path;
            problem.Extensions["traceId"] = context.TraceIdentifier;
            if (exception is RequestValidationException { Errors: not null } validationException)
            {
                problem.Extensions["errors"] = validationException.Errors;
            }

            var responseBody = JsonSerializer.Serialize(problem, ProblemJsonOptions);
            await context.Response.WriteAsync(responseBody, context.RequestAborted);
        }
    }

    private static (int Status, string Title, string Detail) MapException(Exception exception)
    {
        if (exception is RequestValidationException validation)
        {
            return (StatusCodes.Status400BadRequest, "Invalid request", validation.Message);
        }

        if (exception is PayloadTooLargeException)
        {
            return (StatusCodes.Status413PayloadTooLarge, "Payload too large", exception.Message);
        }

        if (exception is BadHttpRequestException badRequest)
        {
            return (badRequest.StatusCode, "Invalid request", badRequest.Message);
        }

        if (exception is PdfDocumentFormatException)
        {
            return (StatusCodes.Status400BadRequest, "Invalid PDF", "The uploaded PDF could not be read.");
        }

        if (Contains<SqlException>(exception))
        {
            return (StatusCodes.Status503ServiceUnavailable, "Database unavailable", "SQL Server is unavailable or could not complete the request.");
        }

        if (exception is UpstreamServiceException)
        {
            return (StatusCodes.Status502BadGateway, "AI service error", exception.Message);
        }

        if (Contains<HttpRequestException>(exception) || Contains<TaskCanceledException>(exception))
        {
            return (StatusCodes.Status503ServiceUnavailable, "AI service unavailable", "Ollama is unavailable or did not respond before the configured timeout.");
        }

        return (StatusCodes.Status500InternalServerError, "Internal server error", "An unexpected error occurred.");
    }

    private static bool Contains<TException>(Exception exception) where TException : Exception
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is TException)
            {
                return true;
            }
        }

        return false;
    }
}
