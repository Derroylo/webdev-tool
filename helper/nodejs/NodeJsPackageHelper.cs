using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Spectre.Console;

namespace WebDev.Tool.Helper.NodeJs
{
    public partial class NodeJsPackageHelper(IExecCommand _execCommand) : INodeJsPackageHelper
    {
        [GeneratedRegex(@"(@?[a-z0-9\-]+(?:/[a-z0-9\-]+)?)@([0-9.]+)")]
        private static partial Regex NodeJsPackageMatchRegex();

        public List<string> GetCurrentInstalledNodeJSPackages(string packageListOutput = null)
        {
            packageListOutput ??= _execCommand.Exec("npm list -g --depth=0 --json");

            if (string.IsNullOrWhiteSpace(packageListOutput))
            {
                return [];
            }

            // Try JSON parsing first (supports scoped packages like @angular/cli)
            var jsonStart = packageListOutput.IndexOf('{');
            if (jsonStart >= 0)
            {
                try
                {
                    using var doc = JsonDocument.Parse(packageListOutput[jsonStart..]);
                    if (doc.RootElement.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Object)
                    {
                        return deps.EnumerateObject()
                            .Select(p => p.Name)
                            .Where(name => name != "npm" && name != "corepack")
                            .ToList();
                    }

                    return [];
                }
                catch (JsonException)
                {
                    // Fall back to regex parsing below
                }
            }

            List<string> packages = packageListOutput.Split("\n").ToList();
            List<string> filteredPackages = [];

            foreach (string package in packages)
            {
                Match match = NodeJsPackageMatchRegex().Match(package);

                if (match.Success && match.Groups[1].Value != "npm" && match.Groups[1].Value != "corepack")
                {
                    filteredPackages.Add(match.Groups[1].Value);
                }
            }

            return filteredPackages;
        }

        public void InstallPackages(string[] newPackages, bool debug = false)
        {
            string packages = string.Join(" ", newPackages);

            var installRes = _execCommand.Exec("npm install -g " + packages);
            AnsiConsole.MarkupLine("Installing packages...[green1]Done[/]");

            if (debug)
            {
                AnsiConsole.WriteLine(installRes);
            }
        }
    }
}
