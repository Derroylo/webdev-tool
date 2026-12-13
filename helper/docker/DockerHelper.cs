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
    public class DockerHelper(ExecCommand _execCommand, IDockerComposeHelper _dockerComposeHelper, IDevContainerHelper _devContainerHelper) : IDockerHelper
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
            var containers = new HashSet<string>();

            // 1. Find all running containers managed by devcontainer CLI / IDE extension and their companion services
            var devContainersOutput = _execCommand.Exec("docker ps -q -f status=running -f \"label=devcontainer.local_folder\"");
            if (!string.IsNullOrWhiteSpace(devContainersOutput))
            {
                foreach (var id in devContainersOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var trimmed = id.Trim();
                    if (!string.IsNullOrEmpty(trimmed))
                    {
                        containers.Add(trimmed);
                    }
                }

                var projectsOutput = _execCommand.Exec("docker ps -f status=running -f \"label=devcontainer.local_folder\" --format \"{{.Label \\\"com.docker.compose.project\\\"}}\"");
                if (!string.IsNullOrWhiteSpace(projectsOutput))
                {
                    var projects = projectsOutput
                        .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                        .Select(p => p.Trim())
                        .Where(p => !string.IsNullOrEmpty(p))
                        .Distinct();

                    foreach (var project in projects)
                    {
                        var projectContainers = _execCommand.Exec($"docker ps -q -f status=running -f \"label=com.docker.compose.project={project}\"");
                        if (!string.IsNullOrWhiteSpace(projectContainers))
                        {
                            foreach (var id in projectContainers.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                            {
                                var trimmed = id.Trim();
                                if (!string.IsNullOrEmpty(trimmed))
                                {
                                    containers.Add(trimmed);
                                }
                            }
                        }
                    }
                }
            }

            // 2. Also find running compose service containers started from a .devcontainer directory (e.g. via webdev services start without a running main devcontainer)
            var workingDirOutput = _execCommand.Exec("docker ps -f status=running --format \"{{.ID}}|{{.Label \\\"com.docker.compose.project.working_dir\\\"}}\"");
            if (!string.IsNullOrWhiteSpace(workingDirOutput))
            {
                foreach (var line in workingDirOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = line.Split('|', 2);
                    if (parts.Length == 2)
                    {
                        var id = parts[0].Trim();
                        var workingDir = parts[1].Trim().Replace('\\', '/');
                        if (!string.IsNullOrEmpty(id) && workingDir.EndsWith("/.devcontainer", StringComparison.OrdinalIgnoreCase))
                        {
                            containers.Add(id);
                        }
                    }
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

            // Check if any service still defines a manual container_name
            if (dockerCompose.TryGetValue("services", out var servicesObj) && servicesObj is Dictionary<object, object> services)
            {
                var servicesWithContainerName = new List<string>();
                foreach (var service in services)
                {
                    if (service.Value is Dictionary<object, object> serviceConfig && serviceConfig.ContainsKey("container_name"))
                    {
                        servicesWithContainerName.Add(service.Key.ToString());
                    }
                }

                if (servicesWithContainerName.Count > 0)
                {
                    errors.Add($"Manual 'container_name' is still defined in .devcontainer/docker-compose.yml for service(s): {string.Join(", ", servicesWithContainerName)}. Remove 'container_name' when using top-level 'name'.");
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

        private static Dictionary<object, object> ParseComposeFile(string composeFile)
        {
            try
            {
                var deserializer = new YamlDotNet.Serialization.DeserializerBuilder()
                    .WithNamingConvention(CamelCaseNamingConvention.Instance)
                    .Build();
                return deserializer.Deserialize<Dictionary<object, object>>(File.ReadAllText(composeFile));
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