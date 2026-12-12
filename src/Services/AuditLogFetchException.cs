namespace VRCGroupTools.Services;

/// <summary>A failed audit check is distinct from a successful page with no entries.</summary>
public sealed class AuditLogFetchException(string message, Exception? innerException = null)
    : Exception(message, innerException);
