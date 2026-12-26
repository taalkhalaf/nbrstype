using System;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace NbrsType.Services;

internal sealed record UpdateCheckResult(bool Success, bool UpdateAvailable, string LatestVersion, string ReleaseUrl, string Message);

internal static class UpdateService
{
    private const string LatestReleaseApi = "https://api.github.com/repos/taalkhalaf/nbrstype/releases/latest";
    private const string ReleasesPageUrl = "https://github.com/taalkhalaf/nbrstype/releases";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(8)
    };

    static UpdateService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("nbrs.Type/0.6.1");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    internal static Version CurrentVersion
    {
        get
        {
            var ver = Assembly.GetExecutingAssembly().GetName().Version;
            return ver is null ? new Version(0, 6, 1) : new Version(ver.Major, ver.Minor, Math.Max(0, ver.Build));
        }
    }

    internal static async Task<UpdateCheckResult> CheckForUpdatesAsync()
    {
        try
        {
            using var response = await Http.GetAsync(LatestReleaseApi);
            if (!response.IsSuccessStatusCode)
                return new(false, false, "", ReleasesPageUrl, $"تعذر التحقق من التحديثات (HTTP {(int)response.StatusCode}).");

            await using var stream = await response.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var htmlUrl = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? ReleasesPageUrl : ReleasesPageUrl;

            var normalized = tag.TrimStart('v', 'V');
            if (!Version.TryParse(normalized, out var latest))
                return new(false, false, tag, htmlUrl, "تعذر قراءة رقم الإصدار الأحدث.");

            if (latest > CurrentVersion)
                return new(true, true, normalized, htmlUrl, $"يتوفر إصدار جديد: {normalized} (الحالي: {CurrentVersion}).");

            return new(true, false, normalized, htmlUrl, $"أنت تستخدم أحدث إصدار ({CurrentVersion}).");
        }
        catch (Exception ex)
        {
            AppLogger.Error("UpdateCheck", ex);
            return new(false, false, "", ReleasesPageUrl, "تعذر الاتصال بـ GitHub للتحقق من التحديثات.");
        }
    }
}
