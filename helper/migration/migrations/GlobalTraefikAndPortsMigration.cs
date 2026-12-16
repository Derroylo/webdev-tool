using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace WebDev.Tool.Helper.Migration.Migrations;

public class GlobalTraefikAndPortsMigration : IProjectMigration
{
    public string Id => "global-traefik-and-ports";
    public string Name => "Migrate to global Traefik proxy and automatic ports";
    public string Description => "Removes per-project Traefik, connects HTTP services to the global 'webdev-proxy' network, converts host ports to automatic variables, and cleans up devcontainer.json.";
    public int Order => 20;

    private static readonly HashSet<string> HttpServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "devcontainer",
        "mailpit",
        "phpmyadmin",
        "phpcacheadmin"
    };

    private static readonly Dictionary<string, (string EnvVar, string ContainerPort)> AutoPortMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["3306"] = ("WEBDEV_MYSQL_PORT", "3306"),
        ["1025"] = ("WEBDEV_MAILPIT_SMTP_PORT", "1025"),
        ["6379"] = ("WEBDEV_REDIS_PORT", "6379")
    };

    private static readonly HashSet<string> RemovedHttpContainerPorts = new(StringComparer.OrdinalIgnoreCase)
    {
        "8080",
        "8025",
        "80"
    };

    public bool Apply(MigrationContext context)
    {
        var changed = false;

        changed |= MigrateDockerCompose(context);
        changed |= MigrateWebdevYml(context);
        changed |= MigrateDevContainerJson(context);
        changed |= RemoveLocalTraefikDir(context);

        return changed;
    }

    private static bool MigrateDockerCompose(MigrationContext context)
    {
        var composeFile = Path.Combine(context.DevContainerDir, "docker-compose.yml");
        if (!File.Exists(composeFile))
        {
            return false;
        }

        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        Dictionary<object, object> compose;
        try
        {
            compose = deserializer.Deserialize<Dictionary<object, object>>(File.ReadAllText(composeFile));
        }
        catch
        {
            return false;
        }

        if (compose == null || !compose.TryGetValue("services", out var servicesObj) || servicesObj is not Dictionary<object, object> services)
        {
            return false;
        }

        var changed = false;

        // 1. Ensure top-level 'name' is set
        var projectName = GetOrCreateProjectName(compose, context, ref changed);

        // 2. Remove local traefik service
        if (services.Remove("traefik"))
        {
            context.Changes.Add("Removed local 'traefik' service from .devcontainer/docker-compose.yml");
            changed = true;
        }

        // 3. Update services (container_name, networks, ports)
        var usedAutoPortVars = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kvp in services)
        {
            var serviceName = kvp.Key.ToString() ?? string.Empty;
            if (kvp.Value is not Dictionary<object, object> serviceConfig)
            {
                continue;
            }

            // Replace COMPOSE_PROJECT_NAME in container_name
            if (serviceConfig.TryGetValue("container_name", out var cnObj) && cnObj != null)
            {
                var cn = cnObj.ToString() ?? string.Empty;
                if (Regex.IsMatch(cn, @"\$\{?COMPOSE_PROJECT_NAME\b"))
                {
                    var newCn = Regex.Replace(cn, @"\$\{COMPOSE_PROJECT_NAME(?::-[^}]*)?\}|\$COMPOSE_PROJECT_NAME\b", projectName);
                    serviceConfig["container_name"] = newCn;
                    context.Changes.Add($"Updated 'container_name' for service '{serviceName}' from '{cn}' to '{newCn}'");
                    changed = true;
                }
            }

            // Attach HTTP services to global webdev-proxy network with unique alias
            if (HttpServices.Contains(serviceName))
            {
                var alias = $"{projectName}-{serviceName}";
                if (EnsureServiceProxyNetwork(serviceConfig, alias))
                {
                    context.Changes.Add($"Connected service '{serviceName}' to 'webdev-proxy' network with alias '{alias}'");
                    changed = true;
                }
            }

            // Update ports
            if (serviceConfig.TryGetValue("ports", out var portsObj) && portsObj is List<object> ports)
            {
                var newPorts = new List<object>();
                var portsChanged = false;

                foreach (var portEntry in ports)
                {
                    var portStr = portEntry?.ToString()?.Trim() ?? string.Empty;
                    var parts = portStr.Split(':');
                    var containerPort = parts.Length >= 2 ? parts[^1].Trim() : string.Empty;

                    if (HttpServices.Contains(serviceName) && RemovedHttpContainerPorts.Contains(containerPort))
                    {
                        portsChanged = true;
                        context.Changes.Add($"Removed fixed HTTP host port '{portStr}' from service '{serviceName}'");
                        continue;
                    }

                    if (AutoPortMap.TryGetValue(containerPort, out var autoPort))
                    {
                        var existingVarMatch = Regex.Match(portStr, @"\$\{(WEBDEV_[A-Z0-9_]+_PORT):-(\d+)\}");
                        if (existingVarMatch.Success && usedAutoPortVars.Add(existingVarMatch.Groups[1].Value))
                        {
                            newPorts.Add(portEntry);
                            continue;
                        }

                        var targetEnvVar = GetUniqueAutoPortEnvVar(autoPort.EnvVar, serviceName, usedAutoPortVars);
                        var defaultHostPort = ExtractDefaultHostPort(portStr, autoPort.ContainerPort);
                        var updatedPort = $"${{{targetEnvVar}:-{defaultHostPort}}}:{autoPort.ContainerPort}";
                        newPorts.Add(updatedPort);
                        portsChanged = true;
                        context.Changes.Add($"Converted port '{portStr}' of service '{serviceName}' to '{updatedPort}'");
                        continue;
                    }

                    newPorts.Add(portEntry);
                }

                if (portsChanged)
                {
                    if (newPorts.Count == 0)
                    {
                        serviceConfig.Remove("ports");
                    }
                    else
                    {
                        serviceConfig["ports"] = newPorts;
                    }
                    changed = true;
                }
            }
        }

        // 4. Ensure external 'webdev-proxy' network is declared at top level
        if (!compose.TryGetValue("networks", out var networksObj) || networksObj is not Dictionary<object, object> networks)
        {
            networks = new Dictionary<object, object>();
            compose["networks"] = networks;
        }

        if (!networks.ContainsKey("webdev-proxy"))
        {
            networks["webdev-proxy"] = new Dictionary<object, object> { ["external"] = true };
            context.Changes.Add("Added external 'webdev-proxy' network to .devcontainer/docker-compose.yml");
            changed = true;
        }

        if (changed && !context.DryRun)
        {
            // Ensure top-level 'name' is written as the first key in docker-compose.yml
            if (compose.TryGetValue("name", out var topLevelName))
            {
                var orderedCompose = new Dictionary<object, object> { ["name"] = topLevelName };
                foreach (var kvp in compose)
                {
                    if (!Equals(kvp.Key, "name"))
                    {
                        orderedCompose[kvp.Key] = kvp.Value;
                    }
                }
                compose = orderedCompose;
            }

            var serializer = new SerializerBuilder()
                .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
                .Build();
            File.WriteAllText(composeFile, serializer.Serialize(compose));
        }

        return changed;
    }

    private static string GetOrCreateProjectName(Dictionary<object, object> compose, MigrationContext context, ref bool changed)
    {
        if (compose.TryGetValue("name", out var nameObj) && nameObj != null)
        {
            var existing = nameObj.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(existing) && !string.Equals(existing, "devcontainer", StringComparison.OrdinalIgnoreCase))
            {
                return SanitizeName(existing);
            }
        }

        var folderName = Path.GetFileName(context.WorkspacePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var fallback = SanitizeName(folderName + "_devcontainer");
        compose["name"] = fallback;
        context.Changes.Add($"Added top-level 'name: {fallback}' to .devcontainer/docker-compose.yml");
        changed = true;
        return fallback;
    }

    private static bool EnsureServiceProxyNetwork(Dictionary<object, object> serviceConfig, string alias)
    {
        if (serviceConfig.TryGetValue("networks", out var netObj) && netObj is Dictionary<object, object> netDict)
        {
            if (netDict.ContainsKey("webdev-proxy"))
            {
                return false;
            }

            netDict["webdev-proxy"] = new Dictionary<object, object>
            {
                ["aliases"] = new List<object> { alias }
            };
            return true;
        }

        var newNetDict = new Dictionary<object, object>();
        if (netObj is List<object> netList)
        {
            foreach (var n in netList)
            {
                var nStr = n?.ToString();
                if (!string.IsNullOrWhiteSpace(nStr))
                {
                    newNetDict[nStr] = new Dictionary<object, object>();
                }
            }
        }
        else
        {
            newNetDict["webdev-network"] = new Dictionary<object, object>();
        }

        newNetDict["webdev-proxy"] = new Dictionary<object, object>
        {
            ["aliases"] = new List<object> { alias }
        };

        serviceConfig["networks"] = newNetDict;
        return true;
    }

    private static bool MigrateWebdevYml(MigrationContext context)
    {
        var webdevFile = Path.Combine(context.DevContainerDir, "webdev.yml");
        if (!File.Exists(webdevFile))
        {
            return false;
        }

        var lines = File.ReadAllLines(webdevFile).ToList();
        var inServices = false;
        var traefikStart = -1;
        var traefikEnd = -1;
        var traefikIndent = -1;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (Regex.IsMatch(line, @"^services\s*:"))
            {
                inServices = true;
                continue;
            }

            if (inServices && !string.IsNullOrWhiteSpace(line) && !char.IsWhiteSpace(line[0]) && !line.TrimStart().StartsWith('#'))
            {
                if (traefikStart >= 0 && traefikEnd < 0)
                {
                    traefikEnd = i;
                }
                inServices = false;
                continue;
            }

            if (inServices && traefikStart < 0 && Regex.IsMatch(line, @"^\s+traefik\s*:"))
            {
                traefikStart = i;
                traefikIndent = line.TakeWhile(char.IsWhiteSpace).Count();
                continue;
            }

            if (traefikStart >= 0 && traefikEnd < 0 && !string.IsNullOrWhiteSpace(line))
            {
                var indent = line.TakeWhile(char.IsWhiteSpace).Count();
                if (indent <= traefikIndent)
                {
                    traefikEnd = i;
                }
            }
        }

        if (traefikStart < 0)
        {
            return false;
        }

        if (traefikEnd < 0)
        {
            traefikEnd = lines.Count;
        }

        lines.RemoveRange(traefikStart, traefikEnd - traefikStart);
        context.Changes.Add("Removed 'traefik' service entry from .devcontainer/webdev.yml");

        if (!context.DryRun)
        {
            File.WriteAllLines(webdevFile, lines);
        }

        return true;
    }

    private static bool MigrateDevContainerJson(MigrationContext context)
    {
        var devContainerFile = Path.Combine(context.DevContainerDir, "devcontainer.json");
        if (!File.Exists(devContainerFile))
        {
            return false;
        }

        JsonNode root;
        try
        {
            var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            root = JsonNode.Parse(File.ReadAllText(devContainerFile), documentOptions: options);
        }
        catch
        {
            return false;
        }

        if (root is not JsonObject rootObj)
        {
            return false;
        }

        var changed = false;

        if (rootObj.Remove("forwardPorts"))
        {
            context.Changes.Add("Removed 'forwardPorts' from .devcontainer/devcontainer.json");
            changed = true;
        }

        if (rootObj.Remove("portsAttributes"))
        {
            context.Changes.Add("Removed 'portsAttributes' from .devcontainer/devcontainer.json");
            changed = true;
        }

        if (rootObj["containerEnv"] is JsonObject containerEnv && containerEnv.Remove("COMPOSE_PROJECT_NAME"))
        {
            context.Changes.Add("Removed 'COMPOSE_PROJECT_NAME' from 'containerEnv' in .devcontainer/devcontainer.json");
            changed = true;
        }

        if (changed && !context.DryRun)
        {
            var writeOptions = new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            File.WriteAllText(devContainerFile, rootObj.ToJsonString(writeOptions) + Environment.NewLine);
        }

        return changed;
    }

    private static bool RemoveLocalTraefikDir(MigrationContext context)
    {
        var traefikDir = Path.Combine(context.DevContainerDir, "traefik");
        if (!Directory.Exists(traefikDir))
        {
            return false;
        }

        context.Changes.Add("Removed obsolete local .devcontainer/traefik/ directory");

        if (!context.DryRun)
        {
            Directory.Delete(traefikDir, recursive: true);
        }

        return true;
    }

    private static string GetUniqueAutoPortEnvVar(string baseEnvVar, string serviceName, HashSet<string> usedVars)
    {
        if (usedVars.Add(baseEnvVar))
        {
            return baseEnvVar;
        }

        var sanitizedService = Regex.Replace(serviceName.ToUpperInvariant(), @"[^A-Z0-9]+", "_").Trim('_');
        if (string.IsNullOrEmpty(sanitizedService))
        {
            sanitizedService = "EXTRA";
        }

        var prefix = baseEnvVar.EndsWith("_PORT", StringComparison.Ordinal)
            ? baseEnvVar[..^"_PORT".Length]
            : baseEnvVar;

        var candidate = $"{prefix}_{sanitizedService}_PORT";
        var counter = 2;
        while (!usedVars.Add(candidate))
        {
            candidate = $"{prefix}_{sanitizedService}_{counter}_PORT";
            counter++;
        }

        return candidate;
    }

    private static string ExtractDefaultHostPort(string portStr, string fallbackPort)
    {
        var envMatch = Regex.Match(portStr, @"\$\{[^:}]+:-(\d+)\}");
        if (envMatch.Success)
        {
            return envMatch.Groups[1].Value;
        }

        var parts = portStr.Split(':');
        if (parts.Length >= 2)
        {
            var hostPortCandidate = parts[^2].Trim();
            if (int.TryParse(hostPortCandidate, out _))
            {
                return hostPortCandidate;
            }
        }

        return fallbackPort;
    }

    private static string SanitizeName(string name)
    {
        return Regex.Replace(name, @"[^A-Za-z0-9\-_]", "").ToLowerInvariant();
    }
}
