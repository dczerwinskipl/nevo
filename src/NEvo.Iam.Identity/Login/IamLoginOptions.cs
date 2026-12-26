namespace NEvo.Iam.Identity;

/// <summary>
/// The appearance of the login pages (configuration section <c>Iam:Identity:Login</c>). Without settings the pages have the
/// default look. Paths are relative to the content root of the host.
/// </summary>
public sealed class IamLoginOptions
{
    /// <summary>The name on every page and in its title.</summary>
    public string Name { get; set; } = "nevo Identity";

    /// <summary>An SVG, PNG or WebP file shown in place of the name.</summary>
    public string? Logo { get; set; }

    /// <summary>The logo of the dark theme. Null: <see cref="Logo"/> serves both themes.</summary>
    public string? LogoDark { get; set; }

    /// <summary>
    /// The brand color, for example <c>#0f766e</c>. The default pages derive buttons, links and focus rings from it and darken a
    /// color that is too light for white text.
    /// </summary>
    public string? Color { get; set; }

    /// <summary>
    /// The directory of a custom template. It has an <c>index.html</c> and a <c>template.json</c>, which lists its screens; IAM shows
    /// the default page for every other screen.
    /// </summary>
    public string? Template { get; set; }
}
