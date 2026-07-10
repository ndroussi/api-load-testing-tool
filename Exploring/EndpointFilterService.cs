using System.Text.RegularExpressions;
using Microsoft.Extensions.FileSystemGlobbing;
using Spectre.Console;
using Accellware.ApiLoadTest.Models;

namespace Accellware.ApiLoadTest.Exploring;

public static class EndpointFilterService
{
    public static List<DiscoveredEndpoint> FilterEndpoints(
        List<DiscoveredEndpoint> endpoints,
        List<string> includePatterns,
        List<string> excludePatterns)
    {
        var normalizedIncludes = NormalizePatterns(includePatterns);
        var normalizedExcludes = NormalizePatterns(excludePatterns);

        var accepted = new List<DiscoveredEndpoint>();
        int excludedCount = 0;

        foreach (var endpoint in endpoints)
        {
            if (IsPathAllowed(endpoint.Path, normalizedIncludes, normalizedExcludes))
            {
                accepted.Add(endpoint);
            }
            else
            {
                excludedCount++;
            }
        }

        try
        {
            AnsiConsole.MarkupLine($"[cyan]Discovered {endpoints.Count} total endpoints. Filtered down to {accepted.Count} active endpoints ({excludedCount} excluded by wildcard rules).[/]");
        }
        catch
        {
            // Fallback for non-ANSI or test environments
            Console.WriteLine($"Discovered {endpoints.Count} total endpoints. Filtered down to {accepted.Count} active endpoints ({excludedCount} excluded by wildcard rules).");
        }

        return accepted;
    }

    public static bool IsPathAllowed(string path, List<string> includePatterns, List<string> excludePatterns)
    {
        var normalizedPath = NormalizePath(path);
        var normalizedIncludes = NormalizePatterns(includePatterns);
        var normalizedExcludes = NormalizePatterns(excludePatterns);

        // Superior Priority: Exclude check first
        foreach (var excludePattern in normalizedExcludes)
        {
            if (MatchesPattern(normalizedPath, excludePattern))
            {
                return false;
            }
        }

        // Include check
        if (normalizedIncludes.Count > 0)
        {
            foreach (var includePattern in normalizedIncludes)
            {
                if (MatchesPattern(normalizedPath, includePattern))
                {
                    return true;
                }
            }
            return false;
        }

        return true;
    }

    private static string NormalizePath(string path)
    {
        return path.TrimStart('/').TrimEnd('/');
    }

    private static List<string> NormalizePatterns(List<string> rawPatterns)
    {
        var result = new List<string>();
        foreach (var raw in rawPatterns)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var split = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var item in split)
            {
                var cleaned = NormalizePath(item);
                if (!string.IsNullOrEmpty(cleaned))
                {
                    result.Add(cleaned);
                }
            }
        }
        return result;
    }

    private static bool MatchesPattern(string normalizedPath, string pattern)
    {
        var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
        matcher.AddInclude(pattern);
        return matcher.Match(normalizedPath).HasMatches;
    }
}
