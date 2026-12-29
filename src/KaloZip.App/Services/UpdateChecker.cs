using System.Net.Http;
using System.Text.Json;
using KaloZip.Core;

namespace KaloZip.App.Services;

public enum UpdateStatus
{
    UpToDate,
    UpdateAvailable,
    Error,
}

public sealed record UpdateCheckResult(UpdateStatus Status, string Message, string? ReleaseUrl = null, Version? LatestVersion = null);

/// <summary>
/// On-demand, zero-telemetry update checker against GitHub (limbo666/KaloZip).
/// Only runs when the user explicitly clicks "Check for updates".
/// </summary>
public static class UpdateChecker
{
    private const string LatestReleaseApi = "https://api.github.com/repos/limbo666/KaloZip/releases/latest";
    private const string TagsApi = "https://api.github.com/repos/limbo666/KaloZip/tags";
    private const string ReleasesPage = "https://github.com/limbo666/KaloZip/releases";

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"KaloZip/{ProductInfo.Version}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            // Try formal GitHub Releases first.
            using (var releaseResp = await Client.GetAsync(LatestReleaseApi, ct).ConfigureAwait(false))
            {
                if (releaseResp.IsSuccessStatusCode)
                {
                    var json = await releaseResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
                    var htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() : ReleasesPage;
                    if (TryParseTagVersion(tag, out var latest))
                    {
                        return BuildResult(latest, htmlUrl ?? ReleasesPage);
                    }
                }
            }

            // Fall back to repository tags when no formal Release has been published yet.
            using (var tagsResp = await Client.GetAsync(TagsApi, ct).ConfigureAwait(false))
            {
                if (tagsResp.IsSuccessStatusCode)
                {
                    var json = await tagsResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(json);
                    Version? best = null;
                    string? bestTag = null;
                    foreach (var item in doc.RootElement.EnumerateArray())
                    {
                        var tag = item.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
                        if (TryParseTagVersion(tag, out var parsed) && (best is null || parsed > best))
                        {
                            best = parsed;
                            bestTag = tag;
                        }
                    }

                    if (best is not null)
                    {
                        return BuildResult(best, $"https://github.com/limbo666/KaloZip/releases/tag/{bestTag}");
                    }
                }
            }

            return new UpdateCheckResult(UpdateStatus.Error, "No releases found on GitHub yet.");
        }
        catch (TaskCanceledException)
        {
            return new UpdateCheckResult(UpdateStatus.Error, "Update check timed out. Check your internet connection.");
        }
        catch (HttpRequestException)
        {
            return new UpdateCheckResult(UpdateStatus.Error, "Couldn't reach GitHub. You may be offline.");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(UpdateStatus.Error, $"Update check failed: {ex.Message}");
        }
    }

    private static UpdateCheckResult BuildResult(Version latest, string url)
    {
        var current = ProductInfo.ParsedVersion;
        if (latest > current)
        {
            return new UpdateCheckResult(
                UpdateStatus.UpdateAvailable,
                $"Update available: v{latest} (you have v{current}).",
                url,
                latest);
        }

        return new UpdateCheckResult(
            UpdateStatus.UpToDate,
            $"You're up to date (v{current}).",
            url,
            latest);
    }

    private static bool TryParseTagVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag))
        {
            return false;
        }

        var cleaned = tag.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        if (!Version.TryParse(cleaned, out var parsed))
        {
            return false;
        }

        version = new Version(
            parsed.Major,
            Math.Max(parsed.Minor, 0),
            Math.Max(parsed.Build, 0),
            Math.Max(parsed.Revision, 0));
        return true;
    }
}
