namespace FieldEvents.Application.Common;

public sealed class NotFoundException(string what, object key) : Exception($"{what} '{key}' was not found.");

/// <summary>Raised when the stored row changed since it was read (optimistic concurrency).</summary>
public sealed class ConcurrencyConflictException(string message) : Exception(message);

/// <summary>A unique index was violated (e.g. two concurrent ingestions with the same IngestionId).</summary>
public sealed class DuplicateKeyException(string message, Exception inner) : Exception(message, inner);
