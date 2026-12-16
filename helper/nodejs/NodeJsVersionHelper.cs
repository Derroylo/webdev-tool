using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using WebDev.Tool.Helper.Internal.Config.Sections;
using Spectre.Console;

namespace WebDev.Tool.Helper.NodeJs
{
    public partial class NodeJsVersionHelper(
        INodeJsPackageHelper _nodeJsPackageHelper,
        NodeJsConfig _nodeJsConfig,
        IExecCommand _execCommand
    ) : INodeJsVersionHelper
    {
        private static readonly HttpClient _httpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        private const string NodeDistIndexUrl = "https://nodejs.org/dist/index.json";
        private const int MaxRemoteMajorVersions = 6;

        [GeneratedRegex(@"v([0-9]+)\.([0-9]+)\.([0-9]+)")]
        private static partial Regex NodeJsVersionMatchRegex();

        private static string WrapNvmCommand(string nvmCommand)
        {
            return "NVM_SH=\"${NVM_DIR:-/usr/local/share/nvm}/nvm.sh\"; " +
                   "[ -s \"$NVM_SH\" ] || NVM_SH=\"$HOME/.nvm/nvm.sh\"; " +
                   "if [ ! -s \"$NVM_SH\" ]; then echo \"nvm.sh not found\" >&2; exit 127; fi; " +
                   ". \"$NVM_SH\" && " + nvmCommand;
        }

        private (int ExitCode, string Output) RunNvmCommand(string nvmCommand, int timeoutInSeconds = 300)
        {
            return _execCommand.ExecWithExitCode(WrapNvmCommand(nvmCommand), timeoutInSeconds: timeoutInSeconds);
        }

        public string GetCurrentNodeJSVersionOutput()
        {
            var (exitCode, output) = _execCommand.ExecWithExitCode("node -v");
            if (exitCode == 0 && NodeJsVersionMatchRegex().IsMatch(output))
            {
                return output;
            }

            var (_, nvmOutput) = RunNvmCommand("node -v");
            return nvmOutput;
        }

        public string GetCurrentNodeJSVersion()
        {
            string output = GetCurrentNodeJSVersionOutput();
            Match match = NodeJsVersionMatchRegex().Match(output);

            if (!match.Success)
            {
                throw new Exception("Failed to parse the node version command output to find the active version. Make sure you have node installed.");
            }

            return $"{match.Groups[1].Value}.{match.Groups[2].Value}.{match.Groups[3].Value}";
        }

        private string TryGetCurrentNodeJSVersion()
        {
            try
            {
                return GetCurrentNodeJSVersion();
            }
            catch
            {
                return null;
            }
        }

        public List<string> GetAvailableNodeJSVersions()
        {
            return GetSelectableNodeJSVersions()
                .Where(c => !c.IsCustom)
                .Select(c => c.Version)
                .ToList();
        }

        public List<NodeJsVersionChoice> GetSelectableNodeJSVersions()
        {
            var currentVersion = TryGetCurrentNodeJSVersion();
            var installedVersions = GetInstalledNodeJSVersions();
            var remoteVersions = GetRemoteNodeJSVersions();

            var choicesByVersion = new Dictionary<string, (Version SemVer, string Lts, bool IsInstalled, bool IsCurrent)>();

            foreach (var (version, lts) in remoteVersions)
            {
                if (Version.TryParse(version, out var parsed))
                {
                    choicesByVersion[version] = (
                        parsed,
                        lts,
                        installedVersions.Contains(version),
                        version == currentVersion
                    );
                }
            }

            foreach (var version in installedVersions)
            {
                if (!choicesByVersion.ContainsKey(version) && Version.TryParse(version, out var parsed))
                {
                    choicesByVersion[version] = (
                        parsed,
                        null,
                        true,
                        version == currentVersion
                    );
                }
            }

            return choicesByVersion
                .OrderByDescending(kvp => kvp.Value.SemVer)
                .Select(kvp =>
                {
                    var version = kvp.Key;
                    var (_, lts, isInstalled, isCurrent) = kvp.Value;

                    var label = version;
                    if (!string.IsNullOrEmpty(lts))
                    {
                        label += $" (LTS - {lts})";
                    }
                    if (isCurrent)
                    {
                        label += " [active]";
                    }
                    else if (isInstalled)
                    {
                        label += " [installed]";
                    }

                    return new NodeJsVersionChoice(version, label, isInstalled, isCurrent, lts);
                })
                .ToList();
        }

        private HashSet<string> GetInstalledNodeJSVersions()
        {
            var installed = new HashSet<string>();
            var (exitCode, output) = RunNvmCommand("nvm ls --no-colors", timeoutInSeconds: 30);

            if (exitCode != 0 || string.IsNullOrWhiteSpace(output))
            {
                return installed;
            }

            foreach (var line in output.Split('\n'))
            {
                // Skip alias lines like "default -> 22.14.0 (-> v22.14.0)"
                if (line.Contains("->"))
                {
                    continue;
                }

                var match = NodeJsVersionMatchRegex().Match(line);
                if (match.Success)
                {
                    installed.Add($"{match.Groups[1].Value}.{match.Groups[2].Value}.{match.Groups[3].Value}");
                }
            }

            return installed;
        }

        private List<(string Version, string Lts)> GetRemoteNodeJSVersions()
        {
            // Prefer Node.js official dist index (fast, structured JSON with LTS codenames)
            try
            {
                var json = _httpClient.GetStringAsync(NodeDistIndexUrl).GetAwaiter().GetResult();
                using var doc = JsonDocument.Parse(json);

                var latestByMajor = new Dictionary<int, (string Version, string Lts)>();

                foreach (var entry in doc.RootElement.EnumerateArray())
                {
                    if (!entry.TryGetProperty("version", out var versionProp))
                    {
                        continue;
                    }

                    var rawVersion = versionProp.GetString();
                    if (string.IsNullOrEmpty(rawVersion))
                    {
                        continue;
                    }

                    var match = NodeJsVersionMatchRegex().Match(rawVersion);
                    if (!match.Success)
                    {
                        continue;
                    }

                    var major = int.Parse(match.Groups[1].Value);
                    if (latestByMajor.ContainsKey(major))
                    {
                        continue;
                    }

                    string ltsCodename = null;
                    if (entry.TryGetProperty("lts", out var ltsProp) && ltsProp.ValueKind == JsonValueKind.String)
                    {
                        ltsCodename = ltsProp.GetString();
                    }

                    var version = $"{match.Groups[1].Value}.{match.Groups[2].Value}.{match.Groups[3].Value}";
                    latestByMajor[major] = (version, ltsCodename);

                    if (latestByMajor.Count >= MaxRemoteMajorVersions)
                    {
                        break;
                    }
                }

                if (latestByMajor.Count > 0)
                {
                    return latestByMajor.Values.ToList();
                }
            }
            catch
            {
                // Fall back to nvm ls-remote --lts
            }

            var fallback = new Dictionary<int, (string Version, string Lts)>();
            var (exitCode, output) = RunNvmCommand("nvm ls-remote --lts --no-colors", timeoutInSeconds: 60);
            if (exitCode == 0 && !string.IsNullOrWhiteSpace(output))
            {
                foreach (Match match in NodeJsVersionMatchRegex().Matches(output))
                {
                    var major = int.Parse(match.Groups[1].Value);
                    var version = $"{match.Groups[1].Value}.{match.Groups[2].Value}.{match.Groups[3].Value}";
                    fallback[major] = (version, "LTS");
                }
            }

            return fallback
                .OrderByDescending(kvp => kvp.Key)
                .Take(MaxRemoteMajorVersions)
                .Select(kvp => kvp.Value)
                .ToList();
        }

        private string ResolveNodeJSVersion(string versionInput)
        {
            var trimmed = versionInput.Trim();
            var exactMatch = NodeJsVersionMatchRegex().Match(trimmed.StartsWith('v') ? trimmed : "v" + trimmed);
            if (exactMatch.Success && exactMatch.Value.Length == (trimmed.StartsWith('v') ? trimmed.Length : trimmed.Length + 1))
            {
                return $"{exactMatch.Groups[1].Value}.{exactMatch.Groups[2].Value}.{exactMatch.Groups[3].Value}";
            }

            // Resolve aliases or partial versions (e.g. "22", "lts/*", "lts/jod") via nvm
            var (exitCode, output) = RunNvmCommand($"nvm version-remote {trimmed}", timeoutInSeconds: 60);
            if (exitCode == 0)
            {
                var match = NodeJsVersionMatchRegex().Match(output);
                if (match.Success)
                {
                    return $"{match.Groups[1].Value}.{match.Groups[2].Value}.{match.Groups[3].Value}";
                }
            }

            var (localExitCode, localOutput) = RunNvmCommand($"nvm version {trimmed}", timeoutInSeconds: 30);
            if (localExitCode == 0)
            {
                var match = NodeJsVersionMatchRegex().Match(localOutput);
                if (match.Success)
                {
                    return $"{match.Groups[1].Value}.{match.Groups[2].Value}.{match.Groups[3].Value}";
                }
            }

            return trimmed.TrimStart('v');
        }

        public void SetNewNodeJSVersion(string newVersion)
        {
            AnsiConsole.Status()
                .Start("Changing to NodeJS " + newVersion + ", this can take a few mins.", ctx =>
                {
                    ctx.Status("Resolving NodeJS version...");
                    var resolvedVersion = ResolveNodeJSVersion(newVersion);
                    var currentVersion = TryGetCurrentNodeJSVersion();

                    if (currentVersion == resolvedVersion)
                    {
                        AnsiConsole.WriteLine("NodeJS " + resolvedVersion + " is already the current active one.");
                        return;
                    }

                    List<string> installedPackages = [];
                    if (!string.IsNullOrEmpty(currentVersion))
                    {
                        ctx.Status("Loading installed packages...");
                        var (pkgExitCode, pkgOutput) = RunNvmCommand("npm list -g --depth=0 --json", timeoutInSeconds: 60);
                        if (pkgExitCode == 0)
                        {
                            installedPackages = _nodeJsPackageHelper.GetCurrentInstalledNodeJSPackages(pkgOutput);
                        }
                    }

                    ctx.Status($"Installing and switching to NodeJS {resolvedVersion}...");

                    var (installExitCode, installOutput) = RunNvmCommand($"nvm install {resolvedVersion} && nvm alias default {resolvedVersion}");
                    if (installExitCode != 0)
                    {
                        AnsiConsole.MarkupLine($"[red]Failed to install NodeJS {Markup.Escape(resolvedVersion)}.[/]");
                        if (!string.IsNullOrWhiteSpace(installOutput))
                        {
                            AnsiConsole.WriteLine(installOutput);
                        }
                        return;
                    }

                    // Write the selected version to a file so webdev.sh can run `nvm use` in the parent shell wrapper
                    var applicationDir = AppDomain.CurrentDomain.BaseDirectory;
                    File.WriteAllText(Path.Combine(applicationDir, ".nodejs"), resolvedVersion);

                    if (installedPackages.Count > 0)
                    {
                        ctx.Status("Loading installed packages in the new nodejs version...");

                        var (_, listPackagesOutput) = RunNvmCommand($"nvm use {resolvedVersion} >/dev/null && npm list -g --depth=0 --json", timeoutInSeconds: 60);
                        var installedPackagesNew = _nodeJsPackageHelper.GetCurrentInstalledNodeJSPackages(listPackagesOutput);

                        var missingPackages = installedPackages.Where(p => !installedPackagesNew.Contains(p)).ToList();

                        if (missingPackages.Count > 0)
                        {
                            ctx.Status("Installing packages that are missing in the new version...");
                            RunNvmCommand($"nvm use {resolvedVersion} >/dev/null && npm install -g " + string.Join(" ", missingPackages));
                        }
                    }

                    // Fix .npm folder ownership only if it exists and is not owned by the current user
                    _execCommand.Exec("if [ -d \"$HOME/.npm\" ] && [ \"$(stat -c '%u' \"$HOME/.npm\" 2>/dev/null)\" != \"$(id -u)\" ]; then sudo chown -R \"$(id -un):$(id -gn)\" \"$HOME/.npm\"; fi");

                    ctx.Status("Saving the new active version so it can be restored...");

                    try
                    {
                        _nodeJsConfig.NodeJsVersion = resolvedVersion;

                        AnsiConsole.MarkupLine("Saving the new active version so it can be restored...[green1]Done[/]");
                    }
                    catch
                    {
                        AnsiConsole.MarkupLine("Saving the new active version so it can be restored...[red]Failed[/]");
                    }

                    AnsiConsole.WriteLine("NodeJS has been set to " + resolvedVersion);
                    AnsiConsole.WriteLine("You may need to reload the terminal (execute 'source ~/.bashrc') or open a new terminal to change to the new active version!");
                });
        }
    }
}
