namespace AppDock.Core.Services;

// Mesin pencocokan dan pemeringkatan pencarian aplikasi yang akurat dan bebas noise:
// - Mengutamakan kecocokan Nama Aplikasi (Exact > StartsWith > Awal Kata / CamelCase > Akronim > Substring)
// - Mendukung query multi-kata (semua kata wajib cocok)
// - Hanya mencocokkan nama file executable (mis. "msedge", "cmd", "calc"), BUKAN path folder ("C:\Program Files\...", "shell:AppsFolder\...")
// - Menghindari false positive dari subsequence huruf acak dan kategori generik ("General", "Windows Apps")
public static class AppSearchMatcher
{
    private static readonly HashSet<string> GenericCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "General",
        "Windows Apps",
        "Windows",
        "Start Menu",
        "Applications",
        "Programs",
        "Desktop",
        "Portable",
        "Microsoft Store"
    };

    public static int ScoreApp(
        string? name,
        string? targetPath,
        string? category,
        IEnumerable<string>? tags,
        string? query,
        bool includeCategory = true)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return 1;
        }

        var trimmed = query.Trim();
        var cleanName = (name ?? string.Empty).Trim();
        var exeName = ExtractExecutableFileName(targetPath);

        // 1. Kecocokan langsung pada Nama Aplikasi (prioritas tertinggi)
        var nameScore = ScorePhraseAgainstName(cleanName, trimmed);
        if (nameScore > 0)
        {
            return nameScore;
        }

        // 2. Pencarian multi-kata (misal "ms edge" -> "Microsoft Edge", "vs code" -> "Visual Studio Code")
        var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length > 1)
        {
            if (MatchesAllTokens(cleanName, tokens, out var allWordStart))
            {
                return allWordStart ? 680 : 540;
            }

            // Cek kombinasi Nama + Nama File Executable (tanpa folder path)
            if (!string.IsNullOrEmpty(exeName))
            {
                var combined = $"{cleanName} {exeName}";
                if (MatchesAllTokens(combined, tokens, out _))
                {
                    return 420;
                }
            }

            return 0;
        }

        // 3. Akronim awal kata pada Nama Aplikasi (minimal 2 karakter, misal "vsc" -> "Visual Studio Code", "idm" -> "Internet Download Manager")
        if (trimmed.Length >= 2 && IsWordInitialsPrefix(cleanName, trimmed))
        {
            return 560;
        }

        // 4. Nama file executable saja (bukan path direktori dan bukan URI shell:AppsFolder)
        if (!string.IsNullOrEmpty(exeName))
        {
            if (exeName.Equals(trimmed, StringComparison.OrdinalIgnoreCase)) return 460;
            if (exeName.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase)) return 380;
            if (trimmed.Length >= 2 && exeName.Contains(trimmed, StringComparison.OrdinalIgnoreCase)) return 260;
        }

        // 5. Tag buatan pengguna (minimal 2 karakter)
        if (tags is not null && trimmed.Length >= 2)
        {
            foreach (var rawTag in tags)
            {
                if (string.IsNullOrWhiteSpace(rawTag)) continue;
                var tag = rawTag.Trim();
                if (tag.Equals(trimmed, StringComparison.OrdinalIgnoreCase)) return 320;
                if (tag.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase)) return 240;
                if (trimmed.Length >= 3 && tag.Contains(trimmed, StringComparison.OrdinalIgnoreCase)) return 180;
            }
        }

        // 6. Kategori non-generik (minimal 3 karakter agar kata pendek tidak memunculkan satu kategori penuh)
        if (includeCategory && trimmed.Length >= 3 && !string.IsNullOrWhiteSpace(category))
        {
            var cat = category.Trim();
            if (!GenericCategories.Contains(cat))
            {
                if (cat.Equals(trimmed, StringComparison.OrdinalIgnoreCase)) return 200;
                if (cat.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase)) return 150;
                if (cat.Contains(trimmed, StringComparison.OrdinalIgnoreCase)) return 110;
            }
        }

        return 0;
    }

    public static string ExtractExecutableFileName(string? targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return string.Empty;
        }

        var trimmed = targetPath.Trim();
        if (trimmed.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("ms-", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetFileNameWithoutExtension(trimmed) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static int ScorePhraseAgainstName(string cleanName, string query)
    {
        if (string.IsNullOrEmpty(cleanName))
        {
            return 0;
        }

        if (cleanName.Equals(query, StringComparison.OrdinalIgnoreCase))
        {
            return 1000;
        }

        if (cleanName.StartsWith(query, StringComparison.OrdinalIgnoreCase))
        {
            return 850;
        }

        var idx = cleanName.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return 0;
        }

        // Cek apakah kecocokan berada di awal kata (setelah spasi/-/_/.) atau batas CamelCase (mis. "Note" di "MeNote")
        if (IsWordBoundaryIndex(cleanName, idx))
        {
            return 720;
        }

        // Untuk query 1 huruf, tetap perbolehkan substring nama agar hasil tidak kosong saat baru mengetik huruf pertama,
        // tetapi skornya jauh di bawah StartsWith (850) dan WordStart (720)
        return 500;
    }

    private static bool MatchesAllTokens(string text, string[] tokens, out bool allWordStart)
    {
        allWordStart = true;
        foreach (var token in tokens)
        {
            var idx = text.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                if (allWordStart && !IsWordBoundaryIndex(text, idx))
                {
                    allWordStart = false;
                }
                continue;
            }

            // Dukung token akronim awal kata pada pencarian multi-kata (mis. "vs code" -> "Visual Studio Code")
            if (token.Length >= 2 && IsWordInitialsContains(text, token))
            {
                continue;
            }

            allWordStart = false;
            return false;
        }
        return true;
    }

    private static bool IsWordInitialsContains(string text, string query)
    {
        if (string.IsNullOrEmpty(text) || query.Length < 2)
        {
            return false;
        }

        Span<char> initials = stackalloc char[Math.Min(text.Length, 32)];
        var count = 0;

        for (var i = 0; i < text.Length && count < initials.Length; i++)
        {
            var ch = text[i];
            if (!char.IsLetterOrDigit(ch))
            {
                continue;
            }

            if (IsWordBoundaryIndex(text, i))
            {
                initials[count++] = char.ToLowerInvariant(ch);
            }
        }

        if (count < query.Length)
        {
            return false;
        }

        for (var start = 0; start <= count - query.Length; start++)
        {
            var matched = true;
            for (var j = 0; j < query.Length; j++)
            {
                if (initials[start + j] != char.ToLowerInvariant(query[j]))
                {
                    matched = false;
                    break;
                }
            }
            if (matched) return true;
        }

        return false;
    }

    private static bool IsWordBoundaryIndex(string text, int index)
    {
        if (index <= 0) return true;
        var prev = text[index - 1];
        var curr = text[index];

        if (!char.IsLetterOrDigit(prev))
        {
            return true;
        }

        // Batas CamelCase: huruf kecil diikuti huruf besar (mis. "AppDock" -> 'D', "MeNote" -> 'N')
        return char.IsLower(prev) && char.IsUpper(curr);
    }

    private static bool IsWordInitialsPrefix(string text, string query)
    {
        if (string.IsNullOrEmpty(text) || query.Length < 2)
        {
            return false;
        }

        Span<char> initials = stackalloc char[Math.Min(text.Length, 32)];
        var count = 0;

        for (var i = 0; i < text.Length && count < initials.Length; i++)
        {
            var ch = text[i];
            if (!char.IsLetterOrDigit(ch))
            {
                continue;
            }

            if (IsWordBoundaryIndex(text, i))
            {
                initials[count++] = char.ToLowerInvariant(ch);
            }
        }

        if (count < query.Length)
        {
            return false;
        }

        for (var i = 0; i < query.Length; i++)
        {
            if (initials[i] != char.ToLowerInvariant(query[i]))
            {
                return false;
            }
        }

        return true;
    }
}
