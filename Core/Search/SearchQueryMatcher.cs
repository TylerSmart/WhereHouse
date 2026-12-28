using System.Text.RegularExpressions;

namespace App.Core.Search;

/// <summary>
/// Provides hardware/household synonym expansion, bounded Damerau-Levenshtein typo tolerance,
/// and deterministic relevance scoring for inventory search queries.
/// </summary>
public static partial class SearchQueryMatcher
{
    public const int RankExactCode = 0;
    public const int RankNamePrefix = 1;
    public const int RankNameContains = 2;
    public const int RankDirectField = 3;
    public const int RankSynonymMatch = 4;
    public const int RankFuzzyMatch = 5;
    public const int RankAttachmentText = 6;
    public const int NoMatch = int.MaxValue;

    private static readonly string[][] SynonymGroups =
    [
        ["allen wrench", "hex key", "hex wrench", "allen key"],
        ["zip tie", "cable tie", "ziptie", "wire tie"],
        ["drywall", "sheetrock", "gypsum board"],
        ["locking pliers", "vice grip", "vise grip", "vise-grip"],
        ["adjustable wrench", "crescent wrench", "shifting spanner"],
        ["torx", "star bit", "star driver"],
        ["romex", "nm-b", "nmb cable"],
        ["utility knife", "box cutter", "razor knife", "stanley knife"],
        ["flashlight", "torch", "work light"],
        ["tote", "bin", "tub", "storage box", "storage crate"],
        ["caulk", "sealant", "silicone"],
        ["teflon tape", "ptfe tape", "thread seal tape", "plumber tape"],
        ["duct tape", "duck tape", "gaffer tape"],
        ["velcro", "hook and loop"],
        ["drill", "driver", "drill driver"],
        ["extension cord", "power cord"],
        ["multimeter", "voltmeter", "ohmmeter"],
        ["zener", "diode"],
        ["ethernet", "cat6", "cat5e", "rj45", "patch cable"],
        ["hdmi", "displayport"],
        ["phillips", "crosshead"],
        ["flathead", "slotted"],
        ["zipper bag", "ziploc", "resealable bag"],
        ["super glue", "cyanoacrylate", "ca glue"],
        ["shop vac", "wet dry vac", "wet-dry vacuum"],
        ["zip", "fastener"],
        ["trash bag", "garbage bag", "bin liner"],
        ["headlamp", "headlight"],
        ["propane", "lpg"],
        ["bungee", "bungee cord", "elastic strap"],
    ];

    private static readonly Dictionary<string, string[]> SingleWordSynonyms =
        BuildSingleWordIndex();

    [GeneratedRegex(@"[^\p{L}\p{Nd}\-]+")]
    private static partial Regex WordSplitRegex();

    private static Dictionary<string, string[]> BuildSingleWordIndex()
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in SynonymGroups)
        {
            foreach (var term in group)
            {
                if (term.Contains(' '))
                {
                    continue;
                }

                if (!map.TryGetValue(term, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    map[term] = set;
                }

                foreach (var peer in group)
                {
                    if (!string.Equals(peer, term, StringComparison.OrdinalIgnoreCase))
                    {
                        set.Add(peer);
                    }
                }
            }
        }

        return map.ToDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value.ToArray(),
            StringComparer.OrdinalIgnoreCase
        );
    }

    /// <summary>
    /// Expands multi-word phrases and single-word tokens in a query using bidirectional synonym groups.
    /// Returns the original phrase plus any distinct synonym-substituted query alternatives.
    /// </summary>
    public static IReadOnlyList<string> ExpandPhraseVariants(string? rawQuery)
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return Array.Empty<string>();
        }

        var normalized = NormalizeWhitespace(rawQuery.Trim());
        var variants = new List<string> { normalized };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { normalized };

        foreach (var group in SynonymGroups)
        {
            foreach (var phrase in group)
            {
                var idx = normalized.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    continue;
                }

                // Ensure phrase boundary match
                var validStart = idx == 0 || !char.IsLetterOrDigit(normalized[idx - 1]);
                var endIdx = idx + phrase.Length;
                var validEnd =
                    endIdx >= normalized.Length || !char.IsLetterOrDigit(normalized[endIdx]);

                if (!validStart || !validEnd)
                {
                    continue;
                }

                foreach (var replacement in group)
                {
                    if (string.Equals(replacement, phrase, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var replaced = string.Concat(
                        normalized.AsSpan(0, idx),
                        replacement,
                        normalized.AsSpan(endIdx)
                    );
                    if (seen.Add(replaced))
                    {
                        variants.Add(replaced);
                    }
                }
            }
        }

        return variants;
    }

    public static IReadOnlyList<string> Tokenize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<string>();
        }

        return text.ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// Scores how well a query matches a location or item across its searchable text fields.
    /// Returns <see cref="NoMatch"/> when the query does not match.
    /// </summary>
    public static int ScoreEntityMatch(
        string rawQuery,
        string? shortCode,
        string name,
        IReadOnlyList<string?> directFields,
        IReadOnlyList<string?>? attachmentTexts = null
    )
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return RankDirectField;
        }

        var trimmed = rawQuery.Trim();

        if (
            !string.IsNullOrWhiteSpace(shortCode)
            && shortCode.Equals(trimmed, StringComparison.OrdinalIgnoreCase)
        )
        {
            return RankExactCode;
        }

        var primaryTokens = Tokenize(trimmed);
        var directBest = ScoreTokenList(
            primaryTokens,
            name,
            shortCode,
            directFields,
            allowFuzzy: false
        );

        if (directBest < NoMatch)
        {
            if (name.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return RankNamePrefix;
            }
            if (name.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return RankNameContains;
            }

            return directBest;
        }

        // Check synonym-expanded query phrases
        var variants = ExpandPhraseVariants(trimmed);
        for (var i = 1; i < variants.Count; i++)
        {
            var variantTokens = Tokenize(variants[i]);
            if (
                ScoreTokenList(variantTokens, name, shortCode, directFields, allowFuzzy: false)
                < NoMatch
            )
            {
                return RankSynonymMatch;
            }
        }

        // Check single-word synonyms + fuzzy typo tolerance across direct fields
        var fuzzyScore = ScoreTokenList(
            primaryTokens,
            name,
            shortCode,
            directFields,
            allowFuzzy: true
        );
        if (fuzzyScore < NoMatch)
        {
            return fuzzyScore;
        }

        // Finally check attachment text (PDF manuals/notes) when provided
        if (attachmentTexts is { Count: > 0 })
        {
            var allAttachmentTokensMatch = primaryTokens.All(t =>
                attachmentTexts.Any(txt =>
                    !string.IsNullOrWhiteSpace(txt)
                    && txt.Contains(t, StringComparison.OrdinalIgnoreCase)
                )
            );
            if (allAttachmentTokensMatch)
            {
                return RankAttachmentText;
            }

            for (var i = 1; i < variants.Count; i++)
            {
                var vt = Tokenize(variants[i]);
                if (
                    vt.All(t =>
                        attachmentTexts.Any(txt =>
                            !string.IsNullOrWhiteSpace(txt)
                            && txt.Contains(t, StringComparison.OrdinalIgnoreCase)
                        )
                    )
                )
                {
                    return RankAttachmentText;
                }
            }
        }

        return NoMatch;
    }

    private static int ScoreTokenList(
        IReadOnlyList<string> tokens,
        string name,
        string? shortCode,
        IReadOnlyList<string?> directFields,
        bool allowFuzzy
    )
    {
        if (tokens.Count == 0)
        {
            return RankDirectField;
        }

        var usedSynonym = false;
        var usedFuzzy = false;

        List<string>? wordBag = null;

        foreach (var token in tokens)
        {
            if (ContainsIgnoreCase(shortCode, token) || ContainsIgnoreCase(name, token))
            {
                continue;
            }

            var inFields = false;
            foreach (var field in directFields)
            {
                if (ContainsIgnoreCase(field, token))
                {
                    inFields = true;
                    break;
                }
            }

            if (inFields)
            {
                continue;
            }

            if (!allowFuzzy)
            {
                return NoMatch;
            }

            // Try single-word synonym
            if (SingleWordSynonyms.TryGetValue(token, out var peers))
            {
                var synonymMatched = peers.Any(peer =>
                    ContainsIgnoreCase(name, peer)
                    || directFields.Any(f => ContainsIgnoreCase(f, peer))
                );
                if (synonymMatched)
                {
                    usedSynonym = true;
                    continue;
                }
            }

            // Try bounded Damerau-Levenshtein fuzzy match for tokens length >= 4
            if (token.Length < 4)
            {
                return NoMatch;
            }

            wordBag ??= ExtractWordTokens(name, shortCode, directFields);
            var maxDist = token.Length >= 7 ? 2 : 1;

            var fuzzyMatched = false;
            foreach (var word in wordBag)
            {
                if (Math.Abs(word.Length - token.Length) > maxDist)
                {
                    continue;
                }

                if (DamerauLevenshteinDistance(token, word, maxDist) <= maxDist)
                {
                    fuzzyMatched = true;
                    break;
                }
            }

            if (!fuzzyMatched)
            {
                return NoMatch;
            }

            usedFuzzy = true;
        }

        if (usedFuzzy)
        {
            return RankFuzzyMatch;
        }

        if (usedSynonym)
        {
            return RankSynonymMatch;
        }

        return RankDirectField;
    }

    private static List<string> ExtractWordTokens(
        string name,
        string? shortCode,
        IReadOnlyList<string?> fields
    )
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Collect(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            foreach (var part in WordSplitRegex().Split(value))
            {
                if (part.Length >= 3)
                {
                    words.Add(part.ToLowerInvariant());
                }
            }
        }

        Collect(shortCode);
        Collect(name);
        foreach (var f in fields)
        {
            Collect(f);
        }

        return [.. words];
    }

    public static int DamerauLevenshteinDistance(string source, string target, int maxLimit = 2)
    {
        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var n = source.Length;
        var m = target.Length;
        if (Math.Abs(n - m) > maxLimit)
        {
            return maxLimit + 1;
        }

        var s = source.ToLowerInvariant();
        var t = target.ToLowerInvariant();

        var dp = new int[n + 1, m + 1];
        for (var i = 0; i <= n; i++)
        {
            dp[i, 0] = i;
        }
        for (var j = 0; j <= m; j++)
        {
            dp[0, j] = j;
        }

        for (var i = 1; i <= n; i++)
        {
            var rowMin = int.MaxValue;
            for (var j = 1; j <= m; j++)
            {
                var cost = s[i - 1] == t[j - 1] ? 0 : 1;
                var val = Math.Min(
                    Math.Min(dp[i - 1, j] + 1, dp[i, j - 1] + 1),
                    dp[i - 1, j - 1] + cost
                );

                if (i > 1 && j > 1 && s[i - 1] == t[j - 2] && s[i - 2] == t[j - 1])
                {
                    val = Math.Min(val, dp[i - 2, j - 2] + cost);
                }

                dp[i, j] = val;
                if (val < rowMin)
                {
                    rowMin = val;
                }
            }

            if (rowMin > maxLimit && i < n)
            {
                // Still allow later transpositions/deletions to recover within maxLimit unless clearly impossible
                if (rowMin - (n - i) > maxLimit)
                {
                    return maxLimit + 1;
                }
            }
        }

        return dp[n, m];
    }

    private static bool ContainsIgnoreCase(string? haystack, string needle)
    {
        return !string.IsNullOrEmpty(haystack)
            && haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeWhitespace(string input)
    {
        return string.Join(
            ' ',
            input.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        );
    }
}
