namespace FieldEvents.Domain.Common;

/// <summary>Base type for business-rule violations raised by the domain model.</summary>
public class DomainException(string message) : Exception(message);
