using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Spectre.Console;
using Octokit;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.IO.Compression;
using Semver;
using WebDev.Tool.Helper.Internal.Config.Sections;

namespace WebDev.Tool.Helper.Internal
{
    public class UpdateHelper(IPathHelper _pathHelper) : IUpdateHelper
    {
        public bool IsBetaChannel =>
            string.Equals(Environment.GetEnvironmentVariable("WEBDEV_CHANNEL"), "beta", StringComparison.OrdinalIgnoreCase);

        private string GetTargetDirectory(bool useBeta)
        {
            if (useBeta)
            {
                return Path.Combine(_pathHelper.GetRootDirectory(), "channel", "beta");
            }

            return _pathHelper.GetRootDirectory();
        }

        private bool IsBetaInstalled()
        {
            var betaDir = GetTargetDirectory(true);
            return File.Exists(Path.Combine(betaDir, "webdev-tool.dll"))
                || File.Exists(Path.Combine(betaDir, "webdev-tool"));
        }

        public string CurrentVersion {
            get {
                var currentVersion = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

                string preReleaseName = Assembly.GetExecutingAssembly()
                    ?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                
                // Include PreRelease Version info if it exists
                if (!String.IsNullOrEmpty(preReleaseName) && preReleaseName != currentVersion)
                {
                    currentVersion += preReleaseName;
                }

                return currentVersion;
            }
        }
        
        /// <summary>
        /// Returns the runtime identifier of the running system (e.g. linux-x64, osx-arm64) or null if unsupported.
        /// </summary>
        private static string GetCurrentRuntimeIdentifier()
        {
            string os = OperatingSystem.IsLinux() ? "linux"
                : OperatingSystem.IsMacOS() ? "osx"
                : null;

            string arch = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "x64",
                Architecture.Arm64 => "arm64",
                _ => null
            };

            return os == null || arch == null ? null : $"{os}-{arch}";
        }

        /// <summary>
        /// Selects the release asset matching the current platform.
        /// Every platform uses the name "webdev-tool-{rid}.zip".
        /// </summary>
        private static ReleaseAsset FindAssetForCurrentPlatform(IReadOnlyList<ReleaseAsset> assets)
        {
            var rid = GetCurrentRuntimeIdentifier();

            if (rid == null) {
                return null;
            }

            var expectedName = $"webdev-tool-{rid}.zip";

            return assets.FirstOrDefault(a => string.Equals(a.Name, expectedName, StringComparison.OrdinalIgnoreCase));
        }

        private async Task UpdateCacheFile(bool useBeta)
        {
            var targetDir = GetTargetDirectory(useBeta);
            Directory.CreateDirectory(targetDir);

            GitHubClient client = new GitHubClient(new ProductHeaderValue("webdev-tool"));
            IReadOnlyList<Release> releases = await client.Repository.Release.GetAll("Derroylo", "webdev-tool");
            
            Release lastRelease = null;

            foreach (Release release in releases) {
                if (release.Draft) {
                    continue;
                }

                if (!useBeta && release.Prerelease) {
                    continue;
                }

                if (null == lastRelease) {
                    lastRelease = release;
                }
            }

            if (lastRelease == null || lastRelease.Assets == null || lastRelease.Assets.Count == 0) {
                return;
            }

            var zipAsset = FindAssetForCurrentPlatform(lastRelease.Assets);

            // No build for this platform in the latest release, so do not offer an update
            if (zipAsset == null) {
                return;
            }

            JObject tmp = new JObject(
                new JProperty("last_check", DateTime.Now.ToString("o")), // ISO 8601 format (culture-invariant)
                new JProperty("last_release", lastRelease.TagName.Replace("v", "")),
                new JProperty("download_url", zipAsset.BrowserDownloadUrl)
            );

            File.WriteAllText(Path.Combine(targetDir, "releases.json"), tmp.ToString());
        }

        public async Task<string> GetLatestVersion(bool forceUpdate = false, bool? beta = null)
        {
            var useBeta = beta ?? IsBetaChannel;
            var targetDir = GetTargetDirectory(useBeta);
            var cachePath = Path.Combine(targetDir, "releases.json");

            if (!File.Exists(cachePath) || forceUpdate) {
                await UpdateCacheFile(useBeta);
            }

            if (!File.Exists(cachePath)) {
                return CurrentVersion;
            }

            JObject cacheFile = JObject.Parse(File.ReadAllText(cachePath));

            // Check if we need to update the cache file
            var lastCheck = (DateTime) cacheFile["last_check"];
            var diffHours = (DateTime.Now - lastCheck).TotalHours;

            // If the last check is older then 4 hours, update the cache
            if (diffHours > 4) {
                await UpdateCacheFile(useBeta);

                cacheFile = JObject.Parse(File.ReadAllText(cachePath));
            }
            
            return (string) cacheFile["last_release"];
        }

        public bool IsUpdateAvailable(bool? beta = null)
        {
            var useBeta = beta ?? IsBetaChannel;

            // If targeting beta channel and it is not installed yet, always allow installation
            if (useBeta && !IsBetaInstalled())
            {
                return true;
            }

            var currentVersion = CurrentVersion;

            var latestVersion = GetLatestVersion(false, useBeta).Result;

            SemVersion localVersion = SemVersion.Parse(currentVersion, SemVersionStyles.Strict);
            SemVersion latestRelease = SemVersion.Parse(latestVersion, SemVersionStyles.Strict);

            int versionComparison = localVersion.CompareSortOrderTo(latestRelease);

            if (versionComparison < 0) {
                return true;
            }
            
            return false;
        }

        public async Task<bool> UpdateToLatestRelease(bool? beta = null)
        {
            var useBeta = beta ?? IsBetaChannel;
            var targetDir = GetTargetDirectory(useBeta);
            Directory.CreateDirectory(targetDir);

            var cachePath = Path.Combine(targetDir, "releases.json");
            JObject cacheFile = JObject.Parse(File.ReadAllText(cachePath));
            var zipPath = Path.Combine(targetDir, "webdev-tool.zip");
            var updateDir = Path.Combine(targetDir, "update");

            try {
                var httpClient = new HttpClient();
                var httpResult = await httpClient.GetAsync((string) cacheFile["download_url"]);
                using var resultStream = await httpResult.Content.ReadAsStreamAsync();
                using var fileStream = File.Create(zipPath);

                resultStream.CopyTo(fileStream);
            } catch (Exception e) {
                AnsiConsole.WriteException(e);

                return false;
            }
            
            if (!File.Exists(zipPath)) {
                AnsiConsole.WriteLine("Downloading the latest release failed");

                return false;
            }

            try {
                ZipFile.ExtractToDirectory(zipPath, updateDir, true);
            } catch (Exception e) {
                AnsiConsole.WriteException(e);

                return false;
            }

            return true;
        }
    }
}