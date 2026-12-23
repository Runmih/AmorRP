using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Discord;

public sealed partial class DiscordRewardsService
{
    private const string BrowserCookie = "__Host-AmorDiscord";
    private string? ClientId => config["DiscordRewards:ClientId"];
    private string? Callback => config["DiscordRewards:Callback"];
    private bool OAuthReady => Configured && IsSnowflake(ClientId) && !string.IsNullOrWhiteSpace(config["DiscordRewards:ClientSecret"])
        && Uri.TryCreate(Callback, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.AbsolutePath == "/auth/discord/callback";

    private static ITimeLimitedDataProtector Protector(HttpContext h, string purpose) =>
        h.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector("AmorRP.Discord." + purpose).ToTimeLimitedDataProtector();

    private static string BrowserTicket(HttpContext h, string hash) =>
        Protector(h, "start").Protect(hash, TimeSpan.FromMinutes(10));

    private static IResult Page(HttpContext h, string text, string? url = null)
    {
        h.Response.Headers.CacheControl = "no-store";
        h.Response.Headers["Referrer-Policy"] = "no-referrer";
        h.Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'";
        var link = url == null ? "" : $"<a href='{WebUtility.HtmlEncode(url)}'>Continue to Discord</a>";
        return Results.Content($$"""
            <!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Amor RP · Discord</title><style>body{background:#121418;color:#eee;font:18px/1.6 system-ui;margin:12vh auto;padding:20px;max-width:32em}h1,a{color:#ebc37a}</style>
            <h1>Amor RP · Discord</h1><p>{{WebUtility.HtmlEncode(text)}}</p>{{link}}</html>
            """, "text/html; charset=utf-8");
    }

    private async Task<IResult> BeginDiscordAsync(HttpContext h, CancellationToken ct)
    {
        if (!OAuthReady) return Page(h, "Browser linking is unavailable. Use /amorrp link in Discord.");
        string hash;
        try { hash = Protector(h, "start").Unprotect(h.Request.Query["ticket"].ToString()); }
        catch (CryptographicException) { return Page(h, "Open a new link from your Character page."); }
        var now = time.GetUtcNow();
        var pending = await (from link in db.DiscordLinkCodes
            join player in db.Characters on link.CharacterId equals player.Id
            where link.Hash == hash && link.GroupId == null && link.ExpiresAt > now
            select new { player.DisplayName, player.HomeWorldId }).SingleOrDefaultAsync(ct);
        if (pending == null) return Page(h, "This link has expired. Open a new link from Amor RP.");
        var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        h.Response.Cookies.Append(BrowserCookie, Protector(h, "callback").Protect(state + hash, TimeSpan.FromMinutes(10)),
            new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = TimeSpan.FromMinutes(10) });
        var url = QueryHelpers.AddQueryString("https://discord.com/oauth2/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = ClientId, ["redirect_uri"] = Callback, ["response_type"] = "code",
            ["scope"] = "identify guilds.members.read", ["state"] = state, ["prompt"] = "consent"
        });
        return Page(h, $"Link your Discord to {pending.DisplayName} (world {pending.HomeWorldId})? Continue only if you started this request. Only one character can be linked to your Discord account per season. Continuing will unlink your previous character for this season.", url);
    }

    private async Task<IResult> FinishDiscordAsync(HttpContext h, CancellationToken ct)
    {
        if (!OAuthReady) return Page(h, "Browser linking is disabled.");
        string value;
        try { value = Protector(h, "callback").Unprotect(h.Request.Cookies[BrowserCookie] ?? ""); }
        catch (CryptographicException) { return Page(h, "Open a fresh link in the same browser."); }
        if (value.Length <= 43 || value[..43] != h.Request.Query["state"].ToString())
            return Page(h, "The link could not be verified. Start again from Amor RP.");
        h.Response.Cookies.Delete(BrowserCookie, new CookieOptions { Secure = true, Path = "/" });
        var code = h.Request.Query["code"].ToString();
        if (code.Length is 0 or > 512) return Page(h, "Authorization cancelled. Return to Amor RP.");
        var hash = value[43..];
        var now = time.GetUtcNow();
        var guilds = await (from link in db.DiscordLinkCodes
            join guild in db.DiscordGuilds on link.CommunityId equals guild.CommunityId
            where link.Hash == hash && link.GroupId == null && link.ExpiresAt > now && guild.Active && guild.GroupId != null
            select guild.GuildId).ToArrayAsync(ct);
        if (OfficialGuild is { } official && await db.DiscordLinkCodes.AnyAsync(link =>
            link.Hash == hash && link.GroupId == null && link.ExpiresAt > now, ct))
            guilds = [official, .. guilds.Where(g => g != official)];
        if (guilds.Length == 0) return Page(h, "No connected Discord server or the link expired. Check with your season host.");
        try
        {
            using var client = h.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient("DiscordLink");
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = Callback!,
                ["client_id"] = ClientId!, ["client_secret"] = config["DiscordRewards:ClientSecret"]!
            });
            using var exchange = await client.PostAsync("https://discord.com/api/v10/oauth2/token", form, ct);
            exchange.EnsureSuccessStatusCode();
            var token = await exchange.Content.ReadFromJsonAsync<JsonElement>(ct);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("access_token").GetString());
            var user = await client.GetFromJsonAsync<JsonElement>("https://discord.com/api/v10/users/@me", ct);
            var id = user.GetProperty("id").GetString();
            if (!IsSnowflake(id)) return Page(h, "Could not verify your Discord account.");
            foreach (var guild in guilds)
            {
                using var member = await client.GetAsync($"https://discord.com/api/v10/users/@me/guilds/{guild}/member", ct);
                if (member.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden) continue;
                member.EnsureSuccessStatusCode();
                var info = await member.Content.ReadFromJsonAsync<JsonElement>(ct);
                if (info.TryGetProperty("pending", out var pending) && pending.ValueKind == JsonValueKind.True) continue;
                await RedeemLinkAsync(hash, guild, id!, false, ct);
                return Page(h, "Discord linked. Return to your Character page. It will refresh automatically.");
            }
            return Page(h, "Join a connected Discord server for this season and complete its membership screening, then try again.");
        }
        catch (ApiFault fault) { return Page(h, fault.Message); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return Page(h, "Discord verification failed. Retry from Amor RP or use /amorrp link.");
        }
    }
}
