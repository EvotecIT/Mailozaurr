namespace Mailozaurr;

/// <summary>Represents a sanitized JMAP protocol or method error.</summary>
public sealed class JmapApiException : Exception {
    /// <summary>Creates a JMAP API exception.</summary>
    public JmapApiException(string errorType, string message)
        : base(message) {
        ErrorType = string.IsNullOrWhiteSpace(errorType) ? "unknown" : errorType.Trim();
    }

    internal JmapApiException(string errorType, string message, System.Net.HttpStatusCode statusCode)
        : this(errorType, message) {
        StatusCode = statusCode;
    }

    internal static JmapApiException ForMethod(string errorType, string message) => new(errorType, message) { IsMethodError = true };

    /// <summary>HTTP status of a failed request, when the server answered with one.</summary>
    public System.Net.HttpStatusCode? StatusCode { get; }

    /// <summary>Whether the server processed the request and refused this method call.</summary>
    internal bool IsMethodError { get; private set; }

    /// <summary>JMAP method error type, when supplied by the server.</summary>
    public string ErrorType { get; }
}
