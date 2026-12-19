using System.Text.RegularExpressions;

namespace AppDock.Core.Services;

// Menyamarkan token, password, dan secret sensitif sebelum dicatat ke log UI maupun file log
public static partial class SecretMasker
{
    [GeneratedRegex(@"(?i)(authorization\s*[:=]\s*bearer\s+)([^\s,;""']+)", RegexOptions.Compiled)]
    private static partial Regex AuthBearerRegex();

    [GeneratedRegex(@"(?i)(token|password|passwd|secret|apikey|api_key|bearer|authorization)([\s:=]+)([^\s,;""']+)", RegexOptions.Compiled)]
    private static partial Regex SensitivePairRegex();

    [GeneratedRegex(@"\b(ghp|gho|ghu|ghs|ghr|github_pat)_[A-Za-z0-9_]{10,}\b", RegexOptions.Compiled)]
    private static partial Regex GitHubTokenRegex();

    public static string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var masked = AuthBearerRegex().Replace(input, "$1***REDACTED***");
        masked = SensitivePairRegex().Replace(masked, "$1$2***REDACTED***");
        masked = GitHubTokenRegex().Replace(masked, "***REDACTED_TOKEN***");
        return masked;
    }
}
