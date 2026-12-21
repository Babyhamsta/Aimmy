using Aimmy2.Other;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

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
            var (latestVersion, latestZipUrl, latestZipDigest) = await githubManager.GetLatestReleaseInfo("Babyhamsta", "Aimmy");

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
            await DoUpdate(latestZipUrl, latestZipDigest);
        }

        private async Task DoUpdate(string latestZipUrl, string expectedDigest)
        {
            // Download the newest release of Aimmy to %temp%
            string envTempPath = Path.GetTempPath();
            string localZipPath = Path.Combine(envTempPath, "AimmyUpdate.zip");

            using var response = await client.GetAsync(new Uri(latestZipUrl), HttpCompletionOption.ResponseHeadersRead);

            response.EnsureSuccessStatusCode();
            using var stream = await response.Content.ReadAsStreamAsync();
            string extractPath = Path.Combine(envTempPath, "AimmyUpdate");
            await SaveAndExtractArchiveAsync(stream, localZipPath, extractPath, expectedDigest);

            // Create a batch script to move the files and restart Aimmy
            string? mainAppPath = Environment.ProcessPath;

            string? mainAppDir = Path.GetDirectoryName(mainAppPath) ?? throw new InvalidOperationException("Failed to get the directory name from the main module file path.");

            string batchScriptPath = Path.Combine(mainAppDir!, "update.bat");

            using (StreamWriter sw = new(batchScriptPath))
            {
                sw.WriteLine("@echo off");
                sw.WriteLine("timeout /t 3 /nobreak");
                sw.WriteLine($"xcopy /Y \"{extractPath}\\*\" \"{mainAppDir}\"");
                sw.WriteLine($"start \"\" \"{mainAppPath}\"");
                sw.WriteLine($"del /f \"{localZipPath}\"");
                sw.WriteLine($"rd /s /q \"{extractPath}\"");
                sw.WriteLine($"del /f \"{batchScriptPath}\"");
                sw.WriteLine($"( del /F /Q \"%~f0\" >nul 2>&1 & exit ) >nul");
            }

            Process.Start(batchScriptPath);
            Environment.Exit(0);
        }

        internal static async Task SaveAndExtractArchiveAsync(Stream content, string zipPath, string extractPath, string expectedDigest)
        {
            using (var file = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true))
            {
                await content.CopyToAsync(file);
            }

            await Task.Run(() =>
            {
                using (var file = File.OpenRead(zipPath))
                {
                    string digest = "sha256:" + Convert.ToHexString(SHA256.HashData(file));
                    if (!digest.Equals(expectedDigest, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The downloaded update does not match the checksum published on GitHub.");
                }

                ZipFile.ExtractToDirectory(zipPath, extractPath, true);
            });
        }

        public void Dispose()
        {
            client.Dispose();
        }
    }
}