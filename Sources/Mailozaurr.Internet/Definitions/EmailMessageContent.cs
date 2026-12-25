namespace Mailozaurr.Definitions;

using MimeKit;
using System;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// Represents transport-neutral message content that can be supplied to any Mailozaurr sender.
/// </summary>
/// <remarks>
/// The envelope (sender, recipients, authentication, and transport settings) intentionally remains
/// separate. Use <see cref="FromRenderResult"/> to adapt renderer results such as
/// <c>HtmlForgeX.Email.EmailRenderResult</c> without introducing a package dependency.
/// </remarks>
public sealed class EmailMessageContent {
    /// <summary>Gets or sets the message subject.</summary>
    public string Subject { get; set; } = string.Empty;

    /// <summary>Gets or sets the HTML body.</summary>
    public string HtmlBody { get; set; } = string.Empty;

    /// <summary>Gets or sets the plain-text alternative body.</summary>
    public string TextBody { get; set; } = string.Empty;

    /// <summary>Gets the regular MIME attachments.</summary>
    public IList<AttachmentDescriptor> Attachments { get; } = new List<AttachmentDescriptor>();

    /// <summary>Gets the inline MIME resources referenced from the HTML body by content ID.</summary>
    public IList<AttachmentDescriptor> InlineAttachments { get; } = new List<AttachmentDescriptor>();

    /// <summary>Gets the custom message headers.</summary>
    public IDictionary<string, string> Headers { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Adapts a renderer result exposing <c>Html</c>, <c>PlainText</c>, <c>Subject</c>,
    /// <c>InlineResources</c>, and <c>Attachments</c> properties.
    /// </summary>
    /// <param name="renderResult">Renderer result or an existing <see cref="EmailMessageContent"/>.</param>
    /// <returns>Transport-neutral message content.</returns>
    /// <exception cref="MessageContentException">The object has content that would not be sent.</exception>
#if NET
    [System.Diagnostics.CodeAnalysis.RequiresUnreferencedCode("The renderer and resource types are supplied at run time and must retain their public properties.")]
#endif
    public static EmailMessageContent FromRenderResult(object renderResult) {
        if (renderResult == null) {
            throw new ArgumentNullException(nameof(renderResult));
        }

        if (renderResult is EmailMessageContent content) {
            return content;
        }

        return RenderedContentReader.Read(renderResult, ReadProperty);
    }

#if NET
    [System.Diagnostics.CodeAnalysis.RequiresUnreferencedCode("The renderer and resource types are supplied at run time and must retain their public properties.")]
#endif
    private static bool ReadProperty(object source, string name, out object? value) {
        PropertyInfo? property = source.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
        value = property?.GetValue(source);
        return property != null;
    }
}
