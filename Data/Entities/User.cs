using App.Core.Authentication;

namespace App.Data.Entities;

public sealed class User : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Email { get; set; } = string.Empty;

    public string NormalizedEmail { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;

    public string NormalizedUsername { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public string? ExternalProvider { get; set; }

    public string? ExternalSubjectId { get; set; }

    public string? ThemeSettings { get; set; }

    public bool IsAdmin { get; set; }

    public string Role { get; set; } = AppRoles.User;

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public ICollection<PersonalAccessToken> PersonalAccessTokens { get; set; } =
        new List<PersonalAccessToken>();

    public ICollection<LocationNode> OwnedLocations { get; set; } = new List<LocationNode>();

    public ICollection<InventoryItem> OwnedItems { get; set; } = new List<InventoryItem>();

    public ICollection<ItemAttachment> UploadedAttachments { get; set; } =
        new List<ItemAttachment>();

    public ICollection<QrCode> CreatedQrCodes { get; set; } = new List<QrCode>();

    public ICollection<QrCode> BoundQrCodes { get; set; } = new List<QrCode>();

    public ICollection<Loadout> OwnedLoadouts { get; set; } = new List<Loadout>();

    public ICollection<UserInvite> CreatedInvites { get; set; } = new List<UserInvite>();
}
