namespace Shop.Configuration.Domain;

public sealed class SettingDraft                                       // not audited: unpublished drafts that expire
{
    public Guid Id { get; set; }
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
}
