using Aimmy2.Other;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;

namespace Other
{
    internal class UpdateManager : IDisposable
    {
        private readonly HttpClient client;

        public UpdateManager()
        {
            client = new HttpClient();
        }

        private int CompareVersions(string currentVersion, string latestVersion)
        {
            try
            {
                // Remove 'v' prefix if present
                currentVersion = currentVersion.TrimStart('v', 'V');
                latestVersion = latestVersion.TrimStart('v', 'V');

                // Parse versions
                var current = Version.Parse(currentVersion);
                var latest = Version.Parse(latestVersion);

                return current.CompareTo(latest);
            }
            catch (Exception)
            {

                // Fallback to string comparison if parsing fails
                return string.Compare(currentVersion, latestVersion, StringComparison.OrdinalIgnoreCase);
            }
        }

        public async Task CheckForUpdate(string currentVersion)
        {
            using GithubManager githubManager = new();
            var (latestVersion, latestZipUrl) = await githubManager.GetLatestReleaseInfo("Babyhamsta", "Aimmy");

            if (string.IsNullOrEmpty(latestVersion) || string.IsNullOrEmpty(latestZipUrl))
            {
                LogManager.Log(LogManager.LogLevel.Error, "Failed to get latest release information from Github.", true);
                return;
            }

            // Compare versions
            var comparison = CompareVersions(currentVersion, latestVersion);

            if (comparison == 0)
            {
                LogManager.Log(LogManager.LogLevel.Info, "You are up to date.", true);
                return;
            }
            else if (comparison > 0)
            {
                LogManager.Log(LogManager.LogLevel.Info, $"You are running a newer version ({currentVersion}) than the latest release ({latestVersion}).", true);
                return;
            }

            // Only update if latest version is newer
            LogManager.Log(LogManager.LogLevel.Info, $"A new version is available: {latestVersion}. Current version: {currentVersion}.", true);
            await DoUpdate(latestZipUrl);
        }

        private async Task DoUpdate(string latestZipUrl)
        {
            // Download the newest release of Aimmy to %temp%
            string envTempPath = Path.GetTempPath();
            string localZipPath = Path.Combine(envTempPath, "AimmyUpdate.zip");

            using var response = await client.GetAsync(new Uri(latestZipUrl), HttpCompletionOption.ResponseHeadersRead);

            response.EnsureSuccessStatusCode();
            using var stream = await response.Content.ReadAsStreamAsync();
            string extractPath = Path.Combine(envTempPath, "AimmyUpdate");
            await SaveAndExtractArchiveAsync(stream, localZipPath, extractPath);

            // Create a batch script to move the files and restart Aimmy
            string? mainAppPath = Environment.ProcessPath;

            string? mainAppDir = Path.GetDirectoryName(mainAppPath) ?? throw new InvalidOperationException("Failed to get the directory name from the main module file path.");

            string batchScriptPath = Path.Combine(mainAppDir!, "update.bat");

            await File.WriteAllLinesAsync(batchScriptPath, BuildUpdateScript(localZipPath, extractPath, mainAppDir, mainAppPath!));

            Process.Start(batchScriptPath);
            Environment.Exit(0);
        }

        internal static string[] BuildUpdateScript(string zipPath, string extractPath, string appDir, string appPath) =>
        [
            "@echo off",
            // The script is UTF-8 and the paths can contain a non-ASCII user name.
            "chcp 65001 >nul",
            // The archive ships default settings in bin, which must not replace the user's own.
            // Retries cover the time Aimmy needs to exit and unlock its files.
            $"robocopy \"{extractPath}\" \"{appDir}\" /E /XD \"{Path.Combine(extractPath, "bin")}\" /R:15 /W:1",
            $"start \"\" \"{appPath}\"",
            $"del /f \"{zipPath}\"",
            $"rd /s /q \"{extractPath}\"",
            "( del /F /Q \"%~f0\" >nul 2>&1 & exit ) >nul"
        ];

        internal static async Task SaveAndExtractArchiveAsync(Stream content, string zipPath, string extractPath)
        {
            using (var file = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true))
            {
                await content.CopyToAsync(file);
            }

            await Task.Run(() =>
            {
                // Files left by an interrupted update would be copied along with the new version.
                if (Directory.Exists(extractPath)) Directory.Delete(extractPath, true);
                ZipFile.ExtractToDirectory(zipPath, extractPath);
            });
        }

        public void Dispose()
        {
            client.Dispose();
        }
    }
}