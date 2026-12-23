using System.Text.Encodings.Web;
using NEvo.Iam.LoginUi;

namespace NEvo.IamPoc.Host;

/// <summary>Somebody else's login: no React and no Nevo UI, the same flow and protections.</summary>
internal sealed class OwnLoginScreenRenderer : ILoginScreenRenderer
{
    public IResult Render(HttpContext context, LoginScreen screen)
    {
        static string E(string? value) => HtmlEncoder.Default.Encode(value ?? "");
        static string Field(string label, string name, string type = "text")
            => $"""<label>{label} <input name="{name}" type="{type}"></label>""";

        var fields = screen.Kind switch
        {
            "login" => Field("User", "UserName") + Field("Password", "Password", "password"),
            "forgot-password" => Field("User", "UserName"),
            "reset-password" => Field("New password", "Password", "password"),
            "mfa-start" => Field("Authorization code", "AuthorizationCode"),
            _ => Field("Code", "Code")
        };
        var hidden = string.Concat(screen.Hidden.Select(h => $"""<input type="hidden" name="{E(h.Key)}" value="{E(h.Value)}">"""));
        var form = screen.Action is null ? "" : $"""<form method="post" action="{E(screen.Action)}">{hidden}{fields}<button>Go</button></form>""";
        return Results.Content($"""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><title>ACME</title>
            <style>body{"{"}font:18px Georgia;background:#fff4e0;display:grid;place-items:center;height:100vh{"}"} label,button{"{"}display:block;margin:12px 0{"}"}</style>
            </head><body><main><h1>ACME: {E(screen.Kind)}</h1>
            {(screen.Error is null ? "" : $"<p role=\"alert\">{E(screen.Error)}</p>")}{(screen.Notice is null ? "" : $"<p>{E(screen.Notice)}</p>")}
            {(screen.SharedKey is null ? "" : $"<code>{E(screen.SharedKey)}</code>")}{form}
            {string.Concat((screen.RecoveryCodes ?? []).Select(c => $"<li>{E(c)}</li>"))}<a href="{E(screen.Links.Login)}">login</a></main></body></html>
            """, "text/html; charset=utf-8");
    }
}
