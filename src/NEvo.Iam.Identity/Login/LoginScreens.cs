using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace NEvo.Iam.Identity.Login;

/// <summary>Builds the model of a login page and hands it to the custom template, or to the default one for a screen it does not draw.</summary>
internal sealed partial class LoginScreens : IDisposable
{
    private const string LogoPath = "/_nevo/login-logo";
    private static readonly string[] LogoTypes = [".svg", ".png", ".webp"];

    private readonly IAntiforgery _antiforgery;
    private readonly IamLoginOptions _options;
    private readonly DefaultLoginTemplate _default = new();
    private readonly CustomLoginTemplate? _custom;
    private readonly string? _logo;
    private readonly string? _logoDark;

    public LoginScreens(IOptions<IamIdentityOptions> options, IAntiforgery antiforgery, IHostEnvironment environment)
    {
        _antiforgery = antiforgery;
        _options = options.Value.Login;
        _logo = Locate(_options.Logo, environment);
        _logoDark = Locate(_options.LogoDark, environment) ?? _logo;
        _custom = Locate(_options.Template, environment) is { } directory ? new CustomLoginTemplate(directory) : null;
    }

    /// <summary>
    /// A screen; with an <paramref name="action"/> it has a form, which carries <paramref name="fields"/>, the
    /// <paramref name="returnUrl"/> and the antiforgery token.
    /// </summary>
    public LoginScreen Create(
        HttpContext context, string kind, string? action = null, string returnUrl = IamReturnUrl.Root, params (string Name, string Value)[] fields)
    {
        var hidden = fields.ToDictionary(f => f.Name, f => f.Value);
        if (action is not null)
        {
            if (returnUrl != IamReturnUrl.Root)
                hidden[IamReturnUrl.Parameter] = returnUrl;
            var tokens = _antiforgery.GetAndStoreTokens(context);
            hidden[tokens.FormFieldName] = tokens.RequestToken!;
        }

        string Address(string path) => context.Request.PathBase + path;
        return new LoginScreen(kind)
        {
            Brand = new LoginBrand(
                _options.Name,
                _logo is null ? null : new LoginLogo(Address(LogoPath + "/light"), Address(LogoPath + "/dark")),
                Empty(_options.Color)),
            Action = action is null ? null : Address(action),
            Hidden = hidden,
            Links = new LoginLinks(
                IamReturnUrl.AddTo(Address(IamLoginPaths.Login), returnUrl),
                IamReturnUrl.AddTo(Address(IamLoginPaths.ForgotPassword), returnUrl),
                IamReturnUrl.AddTo(Address(IamLoginPaths.Mfa), returnUrl),
                Address("/"),
                returnUrl == IamReturnUrl.Root ? Address("/") : returnUrl)
        };
    }

    public Task<IResult> RenderAsync(HttpContext context, LoginScreen screen)
        => (_custom?.Draws(screen.Kind) == true ? _custom : (LoginTemplate)_default).RenderAsync(context, screen);

    /// <summary>The files of the templates and the logo. The sign-out page needs them too, so they come with the protocol endpoints.</summary>
    public static void MapFiles(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/_nevo/login/{**path}", (HttpContext context, string path, LoginScreens login) => login._default.File(context, path))
            .ExcludeFromDescription();
        endpoints.MapGet("/_nevo/login-template/{**path}", (HttpContext context, string path, LoginScreens login)
            => login._custom?.File(context, path) ?? Results.NotFound()).ExcludeFromDescription();
        endpoints.MapGet(LogoPath + "/{theme:regex(^(light|dark)$)}", (HttpContext context, string theme, LoginScreens login)
            => Logo(context, theme == "dark" ? login._logoDark : login._logo)).ExcludeFromDescription();
    }

    public static IEnumerable<string> Validate(IamLoginOptions options, IHostEnvironment environment)
    {
        if (string.IsNullOrWhiteSpace(options.Name))
            yield return "Iam:Identity:Login:Name must not be empty.";
        if (Empty(options.Color) is { } color && !HexColor().IsMatch(color))
            yield return $"Iam:Identity:Login:Color must be a color such as #0f766e, not '{color}'.";
        if (Empty(options.LogoDark) is not null && Empty(options.Logo) is null)
            yield return "Iam:Identity:Login:LogoDark needs a Logo for the light theme.";
        foreach (var (key, logo) in new[] { ("Logo", options.Logo), ("LogoDark", options.LogoDark) })
        {
            if (Locate(logo, environment) is not { } file)
                continue;
            if (!LogoTypes.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                yield return $"Iam:Identity:Login:{key} must be an SVG, PNG or WebP file, not '{file}'.";
            else if (!File.Exists(file))
                yield return $"Iam:Identity:Login:{key}: '{file}' does not exist.";
        }

        if (Locate(options.Template, environment) is { } directory && CustomLoginTemplate.Error(directory) is { } error)
            yield return $"Iam:Identity:Login:Template: {error}.";
    }

    public void Dispose() => _custom?.Dispose();

    private static IResult Logo(HttpContext context, string? file)
    {
        if (file is null)
            return Results.NotFound();
        context.Response.Headers.CacheControl = "no-cache";
        return Results.File(file, new FileExtensionContentTypeProvider().TryGetContentType(file, out var type) ? type : null,
            lastModified: File.GetLastWriteTimeUtc(file));
    }

    // An empty setting is an absent one: environment variables cannot be null.
    private static string? Empty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string? Locate(string? path, IHostEnvironment environment)
        => Empty(path) is { } value ? Path.GetFullPath(value, environment.ContentRootPath) : null;

    [GeneratedRegex("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$")]
    private static partial Regex HexColor();
}
