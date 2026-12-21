using System.Net;
using System.Text.RegularExpressions;

namespace NetCheck.Core.Diagnostics;

public static partial class TargetValidator
{
    [GeneratedRegex(@"^[a-zA-Z0-9]([a-zA-Z0-9\-]{0,61}[a-zA-Z0-9])?(\.[a-zA-Z0-9]([a-zA-Z0-9\-]{0,61}[a-zA-Z0-9])?)*$", RegexOptions.Compiled)]
    private static partial Regex HostnameRegex();

    public static bool TryNormalize(string? rawInput, out string host, out string? error)
    {
        host = "";
        error = null;
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            error = "Target host cannot be empty.";
            return false;
        }

        string candidate = rawInput.Trim();
        if (candidate.Contains("://", StringComparison.Ordinal))
        {
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
                candidate = uri.Host;
            else
            {
                error = $"Invalid URL format: '{rawInput}'.";
                return false;
            }
        }
        else if (candidate.Contains('/'))
        {
            candidate = candidate.Split('/')[0];
        }

        if (candidate.Length > 253)
        {
            error = "Target hostname exceeds 253 characters.";
            return false;
        }

        if (IPAddress.TryParse(candidate, out _) || HostnameRegex().IsMatch(candidate))
        {
            host = candidate;
            return true;
        }

        error = $"Invalid target hostname or IP address: '{rawInput}'.";
        return false;
    }
}
