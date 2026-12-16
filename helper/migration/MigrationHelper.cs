using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Spectre.Console;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Helper.Mysql;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace WebDev.Tool.Helper.Migration;

public class MigrationHelper(
    IPathHelper _pathHelper,
    IEnvironmentHelper _environmentHelper,
    GeneralConfig _generalConfig,
    WorkspacesConfig _workspacesConfig,
    IDebugOutputHelper _debugOutputHelper,
    IMysqlHelper _mysqlHelper) : IMigrationHelper
{
    private static List<IProjectMigration> DiscoverMigrations()
    {
        return Assembly.GetExecutingAssembly()
            .GetTypes()
            .Where(t => typeof(IProjectMigration).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract)
            .Select(t => (IProjectMigration)Activator.CreateInstance(t))
            .Where(m => m != null)
            .OrderBy(m => m.Order)
            .ToList();
    }

    public bool HasPendingMigrations()
    {
        var migrations = DiscoverMigrations();
        var workspaces = DiscoverWorkspaces();

        foreach (var (workspaceName, workspacePath) in workspaces)
        {
            var context = new MigrationContext
            {
                WorkspaceName = workspaceName,
                WorkspacePath = workspacePath,
                DryRun = true,
                Debug = false
            };

            foreach (var migration in migrations)
            {
                if (migration.Apply(context))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public bool RunMigrations(bool dryRun = false, bool debug = false)
    {
        var migrations = DiscoverMigrations();
        var workspaces = DiscoverWorkspaces();

        if (workspaces.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]No workspaces with a .devcontainer directory found.[/]");
            return false;
        }

        if (dryRun)
        {
            AnsiConsole.MarkupLine("[yellow]Dry-run mode enabled: no files will be modified.[/]");
        }

        var totalChanges = 0;
        var allSucceeded = true;

        foreach (var (workspaceName, workspacePath) in workspaces)
        {
            AnsiConsole.MarkupLine($"\n[bold blue]Workspace:[/] {Markup.Escape(workspaceName)} [grey]({Markup.Escape(workspacePath)})[/]");

            // Dry-run check first so we only back up databases when migrations will actually apply
            var previewContext = new MigrationContext
            {
                WorkspaceName = workspaceName,
                WorkspacePath = workspacePath,
                DryRun = true,
                Debug = debug
            };

            foreach (var migration in migrations)
            {
                migration.Apply(previewContext);
            }

            if (previewContext.Changes.Count == 0)
            {
                AnsiConsole.MarkupLine("  [green]Already up to date.[/]");
                continue;
            }

            if (dryRun)
            {
                var projectName = ResolveWorkspaceProjectName(workspacePath);
                if (!_environmentHelper.IsRunningInDevContainer())
                {
                    var composeFile = Path.Combine(workspacePath, ".devcontainer", "docker-compose.yml");
                    foreach (var dbService in _mysqlHelper.GetDatabaseServices(composeFile))
                    {
                        if (!string.IsNullOrEmpty(_mysqlHelper.FindContainerId(projectName, dbService)))
                        {
                            previewContext.Changes.Add($"Would back up and restore database service '{dbService}'");
                        }
                    }
                }

                totalChanges += previewContext.Changes.Count;
                foreach (var change in previewContext.Changes)
                {
                    AnsiConsole.MarkupLine($"  [yellow][dry-run][/] {Markup.Escape(change)}");
                }
                continue;
            }

            var preMigrationProjectName = ResolveWorkspaceProjectName(workspacePath);
            var backups = _mysqlHelper.BackupWorkspaceDatabases(workspacePath, preMigrationProjectName, debug);
            if (backups == null)
            {
                AnsiConsole.MarkupLine($"  [red]Aborting migration for workspace '{Markup.Escape(workspaceName)}' because database backup failed. No files were modified.[/]");
                allSucceeded = false;
                continue;
            }

            var context = new MigrationContext
            {
                WorkspaceName = workspaceName,
                WorkspacePath = workspacePath,
                DryRun = false,
                Debug = debug
            };

            foreach (var migration in migrations)
            {
                _debugOutputHelper.WriteInfoOutput($"Running migration '{migration.Id}' on workspace '{workspaceName}'", this);
                migration.Apply(context);
            }

            totalChanges += context.Changes.Count;
            foreach (var change in context.Changes)
            {
                AnsiConsole.MarkupLine($"  [green]✓[/] {Markup.Escape(change)}");
            }

            if (backups.Count > 0 && !_mysqlHelper.RestoreWorkspaceDatabases(workspacePath, backups, debug))
            {
                AnsiConsole.MarkupLine($"  [red]Database restore failed for workspace '{Markup.Escape(workspaceName)}'. Backup files were preserved.[/]");
                allSucceeded = false;
            }
        }

        AnsiConsole.MarkupLine("");
        if (totalChanges == 0)
        {
            AnsiConsole.MarkupLine("[green]All workspaces are already up to date.[/]");
        }
        else if (dryRun)
        {
            AnsiConsole.MarkupLine($"[yellow]Dry-run complete: {totalChanges} change(s) would be applied across {workspaces.Count} workspace(s).[/]");
        }
        else if (allSucceeded)
        {
            AnsiConsole.MarkupLine($"[green]Migration complete: {totalChanges} change(s) applied across {workspaces.Count} workspace(s).[/]");
        }
        else
        {
            AnsiConsole.MarkupLine("[yellow]Migration finished with warnings/errors. Please review the output above.[/]");
        }

        return allSucceeded;
    }

    private static string ResolveWorkspaceProjectName(string workspacePath)
    {
        var composeFile = Path.Combine(workspacePath, ".devcontainer", "docker-compose.yml");
        if (File.Exists(composeFile))
        {
            try
            {
                var deserializer = new DeserializerBuilder()
                    .WithNamingConvention(CamelCaseNamingConvention.Instance)
                    .Build();
                var compose = deserializer.Deserialize<Dictionary<object, object>>(File.ReadAllText(composeFile));
                if (compose != null && compose.TryGetValue("name", out var nameObj) && nameObj != null)
                {
                    var existing = nameObj.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(existing) && !string.Equals(existing, "devcontainer", StringComparison.OrdinalIgnoreCase))
                    {
                        return Regex.Replace(existing, @"[^A-Za-z0-9\-_]", "").ToLowerInvariant();
                    }
                }
            }
            catch
            {
                // Fall back to folder name
            }
        }

        var folderName = Path.GetFileName(workspacePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return Regex.Replace(folderName + "_devcontainer", @"[^A-Za-z0-9\-_]", "").ToLowerInvariant();
    }

    private List<(string Name, string Path)> DiscoverWorkspaces()
    {
        var result = new List<(string Name, string Path)>();
        var mainPath = _pathHelper.GetWorkspacePath(_environmentHelper.IsRunningInDevContainer());

        if (Directory.Exists(Path.Combine(mainPath, ".devcontainer")))
        {
            result.Add(("main", mainPath));
        }

        if (_workspacesConfig.Workspaces != null)
        {
            foreach (var ws in _workspacesConfig.Workspaces)
            {
                if (string.Equals(ws.Key, "main", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var wsPath = ResolveWorkspacePath(mainPath, ws.Key, ws.Value.Folder);
                if (wsPath != null &&
                    !result.Any(r => string.Equals(Path.GetFullPath(r.Path), Path.GetFullPath(wsPath), StringComparison.OrdinalIgnoreCase)))
                {
                    result.Add((ws.Key, wsPath));
                }
            }
        }

        return result;
    }

    private string ResolveWorkspacePath(string mainPath, string workspaceKey, string configuredFolder)
    {
        var folder = string.IsNullOrWhiteSpace(configuredFolder) ? workspaceKey : configuredFolder;

        if (folder.StartsWith("./", StringComparison.Ordinal) || folder.StartsWith("../", StringComparison.Ordinal))
        {
            var relativePath = Path.GetFullPath(Path.Combine(mainPath, folder));
            return Directory.Exists(Path.Combine(relativePath, ".devcontainer")) ? relativePath : null;
        }

        // Default location: <mainPath>/<GeneralConfig.WorkspaceFolder>/<folder>
        if (!string.IsNullOrWhiteSpace(_generalConfig.WorkspaceFolder))
        {
            var configuredPath = Path.GetFullPath(Path.Combine(mainPath, _generalConfig.WorkspaceFolder, folder));
            if (Directory.Exists(Path.Combine(configuredPath, ".devcontainer")))
            {
                return configuredPath;
            }
        }

        // Fallback: directly under <mainPath>/<folder>
        var directPath = Path.GetFullPath(Path.Combine(mainPath, folder));
        return Directory.Exists(Path.Combine(directPath, ".devcontainer")) ? directPath : null;
    }
}
