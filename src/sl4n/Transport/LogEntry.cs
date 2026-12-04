using Microsoft.Extensions.Logging;

namespace Sl4n;

internal readonly struct RawLogEvent
{
    internal readonly LogLevel                               Level;
    internal readonly string                                 Category;
    internal readonly string                                 Message;
    // A COPY, taken on the logging thread (Sl4nLogger.Log). Never MEL's state itself: that can be a
    // view over live objects that are gone — or reused — by the time the worker reads it.
    internal readonly KeyValuePair<string, object?>[]?       StructuredState;
    internal readonly Exception?                             Exception;
    internal readonly List<KeyValuePair<string, object?>>?   ScopeFields;
    internal readonly DateTimeOffset                         Timestamp;

    internal RawLogEvent(
        LogLevel                                    level,
        string                                      category,
        string                                      message,
        KeyValuePair<string, object?>[]?            structuredState,
        Exception?                                  exception,
        List<KeyValuePair<string, object?>>?        scopeFields,
        DateTimeOffset                              timestamp = default)
    {
        Level           = level;
        Category        = category;
        Message         = message;
        StructuredState = structuredState;
        Exception       = exception;
        ScopeFields     = scopeFields;
        Timestamp       = timestamp;
    }
}
