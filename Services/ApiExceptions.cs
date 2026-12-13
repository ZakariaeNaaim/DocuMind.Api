namespace DocuMind.Api.Services;

public sealed class RequestValidationException : Exception
{
    public RequestValidationException(string message) : base(message) { }

    public RequestValidationException(string message, Exception innerException) : base(message, innerException) { }

    public RequestValidationException(IDictionary<string, string[]> errors)
        : base("One or more request fields are invalid.") => Errors = errors;

    public IDictionary<string, string[]>? Errors { get; }
}

public sealed class PayloadTooLargeException(string message) : Exception(message);

public sealed class UpstreamServiceException(string message) : Exception(message);
