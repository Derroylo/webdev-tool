using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Spectre.Console;
using WebDev.Tool.Helper.Docker;
using WebDev.Tool.Helper.Internal;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace WebDev.Tool.Helper.Mysql;

public class MysqlHelper(
    IPathHelper _pathHelper,
    IEnvironmentHelper _environmentHelper,
    IDockerComposeHelper _dockerComposeHelper,
    IExecCommand _execCommand) : IMysqlHelper
{
    private static readonly Deserializer YamlDeserializer = (Deserializer)new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    public List<string> GetDatabaseServices(string composeFile)
    {
        var result = new List<string>();
        if (!File.Exists(composeFile))
        {
            return result;
        }

        Dictionary<object, object> compose;
        try
        {
            compose = YamlDeserializer.Deserialize<Dictionary<object, object>>(File.ReadAllText(composeFile));
        }
        catch
        {
            return result;
        }

        if (compose == null || !compose.TryGetValue("services", out var servicesObj) || servicesObj is not Dictionary<object, object> services)
        {
            return result;
        }

        foreach (var kvp in services)
        {
            var serviceName = kvp.Key?.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(serviceName) || kvp.Value is not Dictionary<object, object> serviceConfig)
            {
                continue;
            }

            if (IsDatabaseService(serviceName, serviceConfig))
            {
                result.Add(serviceName);
            }
        }

        return result;
    }

    public string FindContainerId(string projectName, string serviceName)
    {
        if (string.IsNullOrWhiteSpace(projectName) || string.IsNullOrWhiteSpace(serviceName))
        {
            return null;
        }

        var output = _execCommand.Exec(
            $"docker ps -a -q --filter \"label=com.docker.compose.project={projectName}\" --filter \"label=com.docker.compose.service={serviceName}\""
        ).Trim();

        var firstLine = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        return string.IsNullOrWhiteSpace(firstLine) ? null : firstLine;
    }

    public bool IsContainerRunning(string containerId)
    {
        if (string.IsNullOrWhiteSpace(containerId))
        {
            return false;
        }

        var state = _execCommand.Exec($"docker inspect -f '{{{{.State.Running}}}}' {containerId}").Trim();
        return string.Equals(state, "true", StringComparison.OrdinalIgnoreCase);
    }

    public bool ExportDatabase(string containerId, string outputFilePath, string database = null, bool compress = true, bool debug = false)
    {
        if (string.IsNullOrWhiteSpace(containerId) || string.IsNullOrWhiteSpace(outputFilePath))
        {
            return false;
        }

        var outputDir = Path.GetDirectoryName(outputFilePath);
        if (!string.IsNullOrEmpty(outputDir))
        {
            Directory.CreateDirectory(outputDir);
        }

        var wasRunning = IsContainerRunning(containerId);
        if (!wasRunning)
        {
            var (startExit, startOut) = _execCommand.ExecWithExitCode($"docker start {containerId}");
            if (startExit != 0)
            {
                AnsiConsole.MarkupLine($"[red]Failed to start database container '{Markup.Escape(containerId)}': {Markup.Escape(startOut)}[/]");
                return false;
            }
        }

        try
        {
            if (!WaitForDatabaseReady(containerId))
            {
                AnsiConsole.MarkupLine($"[red]Database container '{Markup.Escape(containerId)}' did not become ready in time.[/]");
                return false;
            }

            string dbArgs;
            if (!string.IsNullOrWhiteSpace(database))
            {
                dbArgs = $"--databases '{EscapeSingleQuotes(database)}'";
            }
            else
            {
                var dbs = GetUserDatabases(containerId);
                if (dbs.Count == 0)
                {
                    if (debug)
                    {
                        AnsiConsole.MarkupLine($"[grey]No user databases found in container '{Markup.Escape(containerId)}', writing empty dump.[/]");
                    }
                    WriteEmptyDump(outputFilePath, compress);
                    return true;
                }

                dbArgs = "--databases " + string.Join(' ', dbs.Select(d => $"'{EscapeSingleQuotes(d)}'"));
            }

            var innerScript =
                $"PASS=\"${{MYSQL_ROOT_PASSWORD:-$MARIADB_ROOT_PASSWORD}}\"; " +
                $"if command -v mariadb-dump >/dev/null 2>&1; then DUMP_BIN=mariadb-dump; else DUMP_BIN=mysqldump; fi; " +
                $"\"$DUMP_BIN\" -h 127.0.0.1 -u root -p\"$PASS\" --single-transaction --routines --triggers --events {dbArgs}";

            var escapedOutput = EscapeSingleQuotes(outputFilePath);
            var useGzip = compress || outputFilePath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
            var pipeCmd = useGzip ? $"gzip > '{escapedOutput}'" : $"cat > '{escapedOutput}'";
            var cmd = $"set -o pipefail; docker exec {containerId} sh -c '{EscapeSingleQuotes(innerScript)}' | {pipeCmd}";

            var (exitCode, output) = _execCommand.ExecWithExitCode(cmd);
            if (exitCode != 0)
            {
                AnsiConsole.MarkupLine($"[red]Database export failed: {Markup.Escape(output)}[/]");
                return false;
            }

            return File.Exists(outputFilePath);
        }
        finally
        {
            if (!wasRunning)
            {
                _execCommand.Exec($"docker stop {containerId}");
            }
        }
    }

    public bool ImportDatabase(string containerId, string inputFilePath, string database = null, bool debug = false)
    {
        if (string.IsNullOrWhiteSpace(containerId) || string.IsNullOrWhiteSpace(inputFilePath) || !File.Exists(inputFilePath))
        {
            return false;
        }

        var wasRunning = IsContainerRunning(containerId);
        if (!wasRunning)
        {
            var (startExit, startOut) = _execCommand.ExecWithExitCode($"docker start {containerId}");
            if (startExit != 0)
            {
                AnsiConsole.MarkupLine($"[red]Failed to start database container '{Markup.Escape(containerId)}': {Markup.Escape(startOut)}[/]");
                return false;
            }
        }

        try
        {
            if (!WaitForDatabaseReady(containerId))
            {
                AnsiConsole.MarkupLine($"[red]Database container '{Markup.Escape(containerId)}' did not become ready in time.[/]");
                return false;
            }

            var dbArg = !string.IsNullOrWhiteSpace(database) ? $" '{EscapeSingleQuotes(database)}'" : string.Empty;
            var innerScript =
                $"PASS=\"${{MYSQL_ROOT_PASSWORD:-$MARIADB_ROOT_PASSWORD}}\"; " +
                $"if command -v mariadb >/dev/null 2>&1; then MYSQL_BIN=mariadb; else MYSQL_BIN=mysql; fi; " +
                $"\"$MYSQL_BIN\" -h 127.0.0.1 -u root -p\"$PASS\"{dbArg}";

            var escapedInput = EscapeSingleQuotes(inputFilePath);
            var isGzip = inputFilePath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
            var readCmd = isGzip ? $"gunzip -c '{escapedInput}'" : $"cat '{escapedInput}'";
            var cmd = $"set -o pipefail; {readCmd} | docker exec -i {containerId} sh -c '{EscapeSingleQuotes(innerScript)}'";

            var (exitCode, output) = _execCommand.ExecWithExitCode(cmd);
            if (exitCode != 0)
            {
                AnsiConsole.MarkupLine($"[red]Database import failed: {Markup.Escape(output)}[/]");
                return false;
            }

            return true;
        }
        finally
        {
            if (!wasRunning)
            {
                _execCommand.Exec($"docker stop {containerId}");
            }
        }
    }

    public List<MysqlBackupInfo> BackupWorkspaceDatabases(string workspacePath, string projectName, bool debug = false)
    {
        var backups = new List<MysqlBackupInfo>();
        if (_environmentHelper.IsRunningInDevContainer())
        {
            return backups;
        }

        var composeFile = Path.Combine(workspacePath, ".devcontainer", "docker-compose.yml");
        var dbServices = GetDatabaseServices(composeFile);
        if (dbServices.Count == 0)
        {
            return backups;
        }

        var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var backupDir = Path.Combine(_pathHelper.GetRootDirectory(), "backups", projectName, timestamp);

        foreach (var service in dbServices)
        {
            var containerId = FindContainerId(projectName, service);
            if (string.IsNullOrEmpty(containerId))
            {
                if (debug)
                {
                    AnsiConsole.MarkupLine($"[grey]No existing container found for database service '{Markup.Escape(service)}', skipping backup.[/]");
                }
                continue;
            }

            var wasRunning = IsContainerRunning(containerId);
            var backupFile = Path.Combine(backupDir, $"{service}.sql.gz");

            AnsiConsole.MarkupLine($"  [blue]Backing up database service '{Markup.Escape(service)}' to {Markup.Escape(backupFile)}...[/]");
            if (!ExportDatabase(containerId, backupFile, compress: true, debug: debug))
            {
                return null;
            }

            backups.Add(new MysqlBackupInfo
            {
                ServiceName = service,
                ProjectName = projectName,
                BackupFilePath = backupFile,
                WasRunning = wasRunning
            });
        }

        return backups;
    }

    public bool RestoreWorkspaceDatabases(string workspacePath, List<MysqlBackupInfo> backups, bool debug = false)
    {
        if (backups == null || backups.Count == 0 || _environmentHelper.IsRunningInDevContainer())
        {
            return true;
        }

        var composeFile = Path.Combine(workspacePath, ".devcontainer", "docker-compose.yml");
        if (!File.Exists(composeFile))
        {
            return false;
        }

        var dockerComposeCmd = GetDockerComposeCommand();
        if (string.IsNullOrEmpty(dockerComposeCmd))
        {
            AnsiConsole.MarkupLine("[red]Neither 'docker compose' nor 'docker-compose' found on this system.[/]");
            return false;
        }

        var envFile = _dockerComposeHelper.ResolveComposePorts(composeFile);
        var envFileArg = !string.IsNullOrEmpty(envFile) ? $"--env-file '{EscapeSingleQuotes(envFile)}' " : string.Empty;
        var projectName = backups[0].ProjectName;
        var servicesArg = string.Join(' ', backups.Select(b => b.ServiceName));

        AnsiConsole.MarkupLine($"  [blue]Recreating database service(s) ({Markup.Escape(servicesArg)}) with migrated configuration...[/]");
        var upCmd = $"{dockerComposeCmd} {envFileArg}-f '{EscapeSingleQuotes(composeFile)}' -p '{EscapeSingleQuotes(projectName)}' up -d {servicesArg}";
        var (upExit, upOut) = _execCommand.ExecWithExitCode(upCmd);
        if (upExit != 0)
        {
            AnsiConsole.MarkupLine($"[red]Failed to start migrated database service(s): {Markup.Escape(upOut)}[/]");
            return false;
        }

        var allRestored = true;
        foreach (var backup in backups)
        {
            var newContainerId = FindContainerId(projectName, backup.ServiceName);
            if (string.IsNullOrEmpty(newContainerId))
            {
                AnsiConsole.MarkupLine($"[red]Could not find recreated container for database service '{Markup.Escape(backup.ServiceName)}'.[/]");
                allRestored = false;
                continue;
            }

            AnsiConsole.MarkupLine($"  [blue]Restoring database service '{Markup.Escape(backup.ServiceName)}' from backup...[/]");
            if (!ImportDatabase(newContainerId, backup.BackupFilePath, debug: debug))
            {
                AnsiConsole.MarkupLine($"[yellow]Backup file is preserved at: {Markup.Escape(backup.BackupFilePath)}[/]");
                allRestored = false;
                continue;
            }

            if (!backup.WasRunning)
            {
                _execCommand.Exec($"docker stop {newContainerId}");
            }

            AnsiConsole.MarkupLine($"  [green]✓ Restored database service '{Markup.Escape(backup.ServiceName)}' (backup kept at {Markup.Escape(backup.BackupFilePath)})[/]");
        }

        return allRestored;
    }

    private bool WaitForDatabaseReady(string containerId, int timeoutSeconds = 60)
    {
        var pingScript =
            "PASS=\"${MYSQL_ROOT_PASSWORD:-$MARIADB_ROOT_PASSWORD}\"; " +
            "if command -v mariadb-admin >/dev/null 2>&1; then " +
            "mariadb-admin ping -h 127.0.0.1 -u root -p\"$PASS\" --silent; " +
            "else mysqladmin ping -h 127.0.0.1 -u root -p\"$PASS\" --silent; fi";

        var cmd = $"docker exec {containerId} sh -c '{EscapeSingleQuotes(pingScript)}'";
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);

        while (DateTime.UtcNow < deadline)
        {
            var (exitCode, _) = _execCommand.ExecWithExitCode(cmd);
            if (exitCode == 0)
            {
                return true;
            }

            Thread.Sleep(1000);
        }

        return false;
    }

    private List<string> GetUserDatabases(string containerId)
    {
        var queryScript =
            "PASS=\"${MYSQL_ROOT_PASSWORD:-$MARIADB_ROOT_PASSWORD}\"; " +
            "if command -v mariadb >/dev/null 2>&1; then MYSQL_BIN=mariadb; else MYSQL_BIN=mysql; fi; " +
            "\"$MYSQL_BIN\" -h 127.0.0.1 -u root -p\"$PASS\" -N -e \"SELECT schema_name FROM information_schema.schemata WHERE schema_name NOT IN ('information_schema','performance_schema','mysql','sys');\"";

        var (exitCode, output) = _execCommand.ExecWithExitCode($"docker exec {containerId} sh -c '{EscapeSingleQuotes(queryScript)}'");
        if (exitCode != 0 || string.IsNullOrWhiteSpace(output))
        {
            return [];
        }

        return output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => !string.IsNullOrEmpty(line) && !line.StartsWith("mysql:", StringComparison.OrdinalIgnoreCase) && !line.StartsWith("mariadb:", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private void WriteEmptyDump(string outputFilePath, bool compress)
    {
        var useGzip = compress || outputFilePath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
        if (useGzip)
        {
            _execCommand.Exec($"printf '' | gzip > '{EscapeSingleQuotes(outputFilePath)}'");
        }
        else
        {
            File.WriteAllText(outputFilePath, string.Empty);
        }
    }

    private string GetDockerComposeCommand()
    {
        var (v2Exit, _) = _execCommand.ExecWithExitCode("docker compose version");
        if (v2Exit == 0)
        {
            return "docker compose";
        }

        var (v1Exit, _) = _execCommand.ExecWithExitCode("command -v docker-compose");
        if (v1Exit == 0)
        {
            return "docker-compose";
        }

        return null;
    }

    private static bool IsDatabaseService(string serviceName, Dictionary<object, object> serviceConfig)
    {
        if (serviceName.StartsWith("mysql", StringComparison.OrdinalIgnoreCase) ||
            serviceName.StartsWith("mariadb", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (serviceConfig.TryGetValue("image", out var imageObj) && imageObj != null)
        {
            var image = imageObj.ToString() ?? string.Empty;
            if (image.Contains("mysql", StringComparison.OrdinalIgnoreCase) ||
                image.Contains("mariadb", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (serviceConfig.TryGetValue("ports", out var portsObj) && portsObj is List<object> ports)
        {
            foreach (var portEntry in ports)
            {
                var portStr = portEntry?.ToString()?.Trim() ?? string.Empty;
                var parts = portStr.Split(':');
                var containerPort = parts.Length >= 2 ? parts[^1].Trim() : string.Empty;
                if (containerPort == "3306")
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string EscapeSingleQuotes(string value) => value.Replace("'", "'\\''");
}
