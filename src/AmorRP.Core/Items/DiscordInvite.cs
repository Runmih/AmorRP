namespace AmorRP.Core.Items;

public static class DiscordInvite
{
    public static bool TryNormalize(string input, out string url)
    {
        url = "";
        if (string.IsNullOrWhiteSpace(input)) return true;
        if (input.Length > 256 || !Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0
            || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            return false;

        var path = uri.AbsolutePath.TrimEnd('/');
        var code = uri.IdnHost switch
        {
            "discord.gg" => path.TrimStart('/'),
            "discord.com" when path.StartsWith("/invite/", StringComparison.Ordinal) => path["/invite/".Length..],
            _ => ""
        };
        if (code.Length is < 1 or > 100 || !code.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')) return false;
        url = "https://discord.gg/" + code;
        return true;
    }
}
