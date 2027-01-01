namespace Shop.Configuration.Domain;

public sealed class FeatureFlag
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
}
