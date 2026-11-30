namespace FieldEvents.Domain.Users;

/// <summary>
/// A system user. In production identities come from the organisation's IdP (Entra ID / AD);
/// this table keeps the local profile (role, display name) keyed by the IdP subject.
/// </summary>
public class AppUser
{
    private AppUser() { } // EF

    public AppUser(Guid id, string userName, string displayName, UserRole role)
    {
        Id = id;
        UserName = userName;
        DisplayName = displayName;
        Role = role;
    }

    public Guid Id { get; private set; }
    public string UserName { get; private set; } = default!;
    public string DisplayName { get; private set; } = default!;
    public UserRole Role { get; private set; }
    public bool IsActive { get; private set; } = true;

    /// <summary>Only for the local demo login. Null when the user authenticates via an external IdP.</summary>
    public string? PasswordHash { get; private set; }

    public void SetPasswordHash(string hash) => PasswordHash = hash;
}
