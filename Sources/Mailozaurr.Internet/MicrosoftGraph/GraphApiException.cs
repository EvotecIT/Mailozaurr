using System;
using System.Net;

namespace Mailozaurr;

/// <summary>
/// Exception thrown when Microsoft Graph API returns an error.
/// </summary>
/// <remarks>
/// Includes the HTTP status code and the response body so that
/// callers can inspect additional error information.
/// </remarks>
public class GraphApiException : Exception, IServerWait {
    /// <summary>
    /// HTTP status code returned by the Graph API.
    /// </summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>
    /// Raw response content returned by the Graph API.
    /// </summary>
    public string ResponseContent { get; }

    /// <summary>
    /// Optional server-provided retry-after delay when throttled.
    /// </summary>
    /// <remarks>A wait of more than five minutes is not made automatically. The message names it then.</remarks>
    public TimeSpan? RetryAfter { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="GraphApiException"/> class.
    /// </summary>
    /// <param name="statusCode">The HTTP status code.</param>
    /// <param name="message">The error message.</param>
    /// <param name="responseContent">Raw response content from the server.</param>
    public GraphApiException(HttpStatusCode statusCode, string message, string responseContent)
        : this(statusCode, message, responseContent, null) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="GraphApiException"/> class.
    /// </summary>
    /// <param name="statusCode">The HTTP status code.</param>
    /// <param name="message">The error message.</param>
    /// <param name="responseContent">Raw response content from the server.</param>
    /// <param name="retryAfter">Optional server-provided retry-after hint.</param>
    public GraphApiException(HttpStatusCode statusCode, string message, string responseContent, TimeSpan? retryAfter)
        : this(statusCode, message, responseContent, retryAfter, null) { }

    internal GraphApiException(HttpStatusCode statusCode, string message, string responseContent, TimeSpan? retryAfter, Exception? innerException)
        : base(GraphRetryHelper.DescribeWait(message, retryAfter), innerException) {
        StatusCode = statusCode;
        ResponseContent = responseContent;
        RetryAfter = retryAfter;
    }
}
