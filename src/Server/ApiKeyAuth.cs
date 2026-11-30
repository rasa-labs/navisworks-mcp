using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Primitives;

namespace NavisworksMcp.Server;

/// <summary>
/// API key check for HTTP mode. Remote MCP clients (e.g. Copilot Studio) support API-key auth with a custom header,
/// so clients send "X-API-Key: key" (or "Authorization: Bearer key").
/// </summary>
public static class ApiKeyAuth
{
    public const string HeaderName = "X-API-Key";

    public static bool IsAuthorized(IHeaderDictionary headers, string? expectedKey)
    {
        if (string.IsNullOrEmpty(expectedKey)) return false;

        if (headers.TryGetValue(HeaderName, out StringValues key) && Matches(key.ToString(), expectedKey))
            return true;

        if (headers.TryGetValue("Authorization", out var auth))
        {
            var value = auth.ToString();
            const string bearer = "Bearer ";
            if (value.StartsWith(bearer, StringComparison.OrdinalIgnoreCase) && Matches(value[bearer.Length..].Trim(), expectedKey))
                return true;
        }
        return false;
    }

    /// <summary>Constant-time comparison so the key can't be guessed by timing.</summary>
    public static bool Matches(string provided, string expected)
    {
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static IApplicationBuilder UseApiKeyAuth(this IApplicationBuilder app, ServerOptions options)
    {
        return app.Use(async (context, next) =>
        {
            if (options.AllowAnonymous || context.Request.Path.StartsWithSegments("/health"))
            {
                await next(context);
                return;
            }

            if (!IsAuthorized(context.Request.Headers, options.ApiKey))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = "Bearer";
                await context.Response.WriteAsync("Unauthorized: send the API key in the X-API-Key header.");
                return;
            }
            await next(context);
        });
    }
}
