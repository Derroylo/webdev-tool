using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Spectre.Console;
using WebDev.Tool.Helper.DevContainer;
using WebDev.Tool.Helper.Internal.Config.Sections;
using YamlDotNet.Serialization.NamingConventions;

namespace WebDev.Tool.Helper.Docker
{
    public class DockerHelper(IExecCommand _execCommand, IDockerComposeHelper _dockerComposeHelper, IDevContainerHelper _devContainerHelper) : IDockerHelper
    {
        private bool _deprecationWarningShown;

        public List<string> GetRunningContainers(string name)
        {
            var containers = new List<string>();

            var result = _execCommand.Exec("docker ps -q -f status=running -f name=" + name);

            if (result.Trim().Length > 0) {
                containers = result.Trim().Split('\n').ToList();
            }

            return containers;
        }

        public List<string> GetRunningDevContainers()
        {
            // One docker call returns all running containers with the labels needed for the lookups below
            var output = _execCommand.Exec("docker ps -f status=running --format \"{{.ID}}|{{.Label \\\"devcontainer.local_folder\\\"}}|{{.Label \\\"com.docker.compose.project\\\"}}|{{.Label \\\"com.docker.compose.project.working_dir\\\"}}\"");

            var rows = new List<(string Id, bool IsDevContainer, string Project, string WorkingDir)>();
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Trim().Split('|', 4);
                if (parts.Length < 4 || string.IsNullOrEmpty(parts[0]))
                {
                    continue;
                }

                rows.Add((
                    parts[0].Trim(),
                    !string.IsNullOrWhiteSpace(parts[1]),
                    parts[2].Trim(),
                    parts[3].Trim().Replace('\\', '/')
                ));
            }

            // 1. Containers managed by devcontainer CLI / IDE extension, and all containers of their compose projects
            var devContainerProjects = rows
                .Where(r => r.IsDevContainer && !string.IsNullOrEmpty(r.Project))
                .Select(r => r.Project)
                .ToHashSet();

            var containers = rows
                .Where(r => r.IsDevContainer || devContainerProjects.Contains(r.Project))
                .Select(r => r.Id)
                .ToHashSet();

            // 2. Compose service containers started from a .devcontainer directory (e.g. via webdev services start without a running main devcontainer)
            foreach (var row in rows)
            {
                if (row.WorkingDir.EndsWith("/.devcontainer", StringComparison.OrdinalIgnoreCase))
                {
                    containers.Add(row.Id);
                }
            }

            return containers.ToList();
        }

        public void StopContainer(string name)
        {
            _execCommand.ExecWithDirectOutput("docker stop " + name);
        }

        public string GetRunningServiceContainerId(string serviceName)
        {
            if (string.IsNullOrWhiteSpace(serviceName))
            {
                return null;
            }

            // 1. Try matching by compose project + service label
            try
            {
                var projectName = GetProjectName();
                if (!string.IsNullOrWhiteSpace(projectName))
                {
                    var projectServiceOutput = _execCommand.Exec($"docker ps -q -f status=running -f \"label=com.docker.compose.project={projectName}\" -f \"label=com.docker.compose.service={serviceName}\"");
                    var containerId = FirstNonEmptyLine(projectServiceOutput);
                    if (!string.IsNullOrEmpty(containerId))
                    {
                        return containerId;
                    }
                }
            }
            catch (InvalidOperationException)
            {
                // Fall through to other lookup strategies
            }

            // 2. Try matching by container_name/alias defined in docker-compose.yml
            var composeFile = _dockerComposeHelper.GetFile();
            if (File.Exists(composeFile))
            {
                var services = _dockerComposeHelper.GetServices(composeFile);
                if (services.TryGetValue(serviceName, out var serviceInfo) && serviceInfo.TryGetValue("alias", out var alias) && !string.IsNullOrWhiteSpace(alias))
                {
                    var aliasOutput = _execCommand.Exec($"docker ps -q -f status=running -f \"name=^/{alias}$\"");
                    var containerId = FirstNonEmptyLine(aliasOutput);
                    if (!string.IsNullOrEmpty(containerId))
                    {
                        return containerId;
                    }
                }
            }

            // 3. Fallback: match by compose service label across projects
            var serviceLabelOutput = _execCommand.Exec($"docker ps -q -f status=running -f \"label=com.docker.compose.service={serviceName}\"");
            var labelContainerId = FirstNonEmptyLine(serviceLabelOutput);
            if (!string.IsNullOrEmpty(labelContainerId))
            {
                return labelContainerId;
            }

            // 4. Fallback: match by exact container name
            var nameOutput = _execCommand.Exec($"docker ps -q -f status=running -f \"name=^/{serviceName}$\"");
            return FirstNonEmptyLine(nameOutput);
        }

        private static string FirstNonEmptyLine(string output)
        {
            if (string.IsNullOrWhiteSpace(output))
            {
                return null;
            }

            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return lines.Length > 0 ? lines[0].Trim() : null;
        }

        public bool ValidateComposeProjectConfig()
        {
            var composeFile = _dockerComposeHelper.GetFile();
            if (!File.Exists(composeFile))
            {
                return true;
            }

            var dockerCompose = ParseComposeFile(composeFile);
            if (dockerCompose == null)
            {
                return true;
            }

            var composeName = GetComposeTopLevelName(dockerCompose);
            if (string.IsNullOrWhiteSpace(composeName))
            {
                ShowDeprecationWarning();
                return true;
            }

            var errors = new List<string>();

            // Check if any service defines a container_name using COMPOSE_PROJECT_NAME
            if (dockerCompose.TryGetValue("services", out var servicesObj) && servicesObj is Dictionary<object, object> services)
            {
                var servicesWithComposeProjectName = new List<string>();
                foreach (var service in services)
                {
                    if (service.Value is Dictionary<object, object> serviceConfig &&
                        serviceConfig.TryGetValue("container_name", out var containerNameObj) &&
                        containerNameObj != null &&
                        Regex.IsMatch(containerNameObj.ToString() ?? string.Empty, @"\$\{?COMPOSE_PROJECT_NAME\b"))
                    {
                        servicesWithComposeProjectName.Add(service.Key.ToString());
                    }
                }

                if (servicesWithComposeProjectName.Count > 0)
                {
                    errors.Add($"'container_name' in .devcontainer/docker-compose.yml still references 'COMPOSE_PROJECT_NAME' for service(s): {string.Join(", ", servicesWithComposeProjectName)}. Use a custom name or remove 'container_name' when using top-level 'name'.");
                }
            }

            // Check if COMPOSE_PROJECT_NAME is still set in .devcontainer/devcontainer.json
            var workspacePath = Environment.GetEnvironmentVariable("WEBDEV_WORKSPACE_FOLDER");
            if (string.IsNullOrEmpty(workspacePath))
            {
                workspacePath = Directory.GetCurrentDirectory();
            }

            var devContainerFile = Path.Combine(workspacePath, ".devcontainer", "devcontainer.json");
            if (File.Exists(devContainerFile))
            {
                try
                {
                    using var doc = _devContainerHelper.ReadDevContainerConfig(workspacePath);
                    if (doc.RootElement.TryGetProperty("containerEnv", out var containerEnv) &&
                        containerEnv.ValueKind == JsonValueKind.Object &&
                        containerEnv.TryGetProperty("COMPOSE_PROJECT_NAME", out _))
                    {
                        errors.Add("'COMPOSE_PROJECT_NAME' is still set in 'containerEnv' of .devcontainer/devcontainer.json. Remove it when using top-level 'name' in docker-compose.yml.");
                    }
                }
                catch
                {
                    // Ignore parse errors here; handled elsewhere
                }
            }

            if (errors.Count > 0)
            {
                AnsiConsole.MarkupLine("[red]Error:[/] Invalid Docker Compose project naming configuration:");
                foreach (var error in errors)
                {
                    AnsiConsole.MarkupLine($"  - [red]{Markup.Escape(error)}[/]");
                }
                return false;
            }

            return true;
        }

        public string GetProjectName()
        {
            var composeFile = _dockerComposeHelper.GetFile();
            if (File.Exists(composeFile))
            {
                var dockerCompose = ParseComposeFile(composeFile);
                var composeName = GetComposeTopLevelName(dockerCompose);
                if (!string.IsNullOrWhiteSpace(composeName))
                {
                    if (!ValidateComposeProjectConfig())
                    {
                        throw new InvalidOperationException("Invalid Docker Compose project naming configuration.");
                    }

                    return SanitizeProjectName(composeName);
                }

                ShowDeprecationWarning();
            }

            // Legacy fallback: folder name + "_devcontainer"
            var projectName = Path.GetFileName(Directory.GetCurrentDirectory()) + "_devcontainer";

            return SanitizeProjectName(projectName);
        }

        private void ShowDeprecationWarning()
        {
            if (_deprecationWarningShown)
            {
                return;
            }

            _deprecationWarningShown = true;
            AnsiConsole.MarkupLine("[yellow]Deprecation Warning:[/] Top-level 'name' is not set in .devcontainer/docker-compose.yml. Falling back to the folder name as project name. This legacy behavior will be removed in version 0.5.");
        }

        private static readonly YamlDotNet.Serialization.IDeserializer ComposeDeserializer = new YamlDotNet.Serialization.DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        private static Dictionary<object, object> ParseComposeFile(string composeFile)
        {
            try
            {
                return ComposeDeserializer.Deserialize<Dictionary<object, object>>(File.ReadAllText(composeFile));
            }
            catch
            {
                return null;
            }
        }

        private static string GetComposeTopLevelName(Dictionary<object, object> dockerCompose)
        {
            if (dockerCompose != null && dockerCompose.TryGetValue("name", out var nameObj) && nameObj != null)
            {
                var composeName = nameObj.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(composeName) && !string.Equals(composeName, "devcontainer", StringComparison.OrdinalIgnoreCase))
                {
                    return composeName;
                }
            }

            return null;
        }

        private static string SanitizeProjectName(string projectName)
        {
            return Regex.Replace(projectName, @"[^A-Za-z0-9\-_]", "").ToLower();
        }
    }
}