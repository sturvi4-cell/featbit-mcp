namespace FeatBit.McpServer.Tools;

/// <summary>
/// Stops a tool before it changes anything. The message is returned to the caller; when
/// <see cref="RawResponse"/> is set, the upstream API response is returned unchanged instead.
/// </summary>
internal sealed class ToolInputException(string message, string? rawResponse = null) : Exception(message)
{
    public string? RawResponse { get; } = rawResponse;
}
