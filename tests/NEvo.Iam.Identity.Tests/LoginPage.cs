using System.Text.Json;
using System.Text.RegularExpressions;

namespace NEvo.Iam.Identity.Tests;

/// <summary>The screen model that IAM writes into a login page, read as a template reads it.</summary>
public sealed class LoginPage
{
    private readonly JsonElement _model;

    private LoginPage(JsonElement model) => _model = model;

    public string Kind => Text("kind")!;

    public string? Error => Text("error");

    public string? Notice => Text("notice");

    public string? Action => Text("action");

    public JsonElement Model => _model;

    public static LoginPage Read(string html)
    {
        var json = Regex.Match(html, "<script type=\"application/json\" id=\"nevo-iam-screen\">(.*?)</script>", RegexOptions.Singleline);
        return json.Success
            ? new LoginPage(JsonDocument.Parse(json.Groups[1].Value).RootElement.Clone())
            : throw new Xunit.Sdk.XunitException("The page has no screen model: " + html);
    }

    public string? Text(string name) => _model.TryGetProperty(name, out var value) ? value.GetString() : null;

    /// <summary>The form POST of the page: its hidden fields plus <paramref name="fields"/>.</summary>
    public HttpRequestMessage Submit(params (string Key, string Value)[] fields)
    {
        var values = _model.GetProperty("hidden").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        foreach (var (key, value) in fields)
            values[key] = value;
        return new HttpRequestMessage(HttpMethod.Post, Action) { Content = new FormUrlEncodedContent(values) };
    }
}
