namespace Shop.Configuration.Domain;

public sealed class Setting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public bool IsSecret { get; set; }
}
