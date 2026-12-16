using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using Spectre.Console;
using Spectre.Console.Cli;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Helper.Workspaces;

namespace WebDev.Tool.Commands.tasks;

internal class RunTasksCommand(
    IDebugOutputHelper _debugOutputHelper, 
    IEnvironmentHelper _environmentHelper, 
    IPathHelper _pathHelper, 
    TasksConfig _tasksConfig, 
    GeneralConfig _generalConfig, 
    WorkspacesConfig _workspacesConfig,
    IWorkspaceHelper _workspaceHelper,
    IExecCommand _execCommand
    ) : Command<RunTasksCommand.Settings>
{
    public class Settings : LogCommandSettings
    {
        [CommandOption("-n|--not-main")]
        [Description("Execute commands only with the flag IsMain set to false")]
        [DefaultValue(false)]
        public bool IsNotMain { get; set; }
    }
    
    public override int Execute(CommandContext context, Settings settings)
    {
        _debugOutputHelper.WriteInfoOutput("Executing RunTasksCommand", this);
        
        string sectionName = context.Data?.ToString();
        
        var workspacePath = Environment.GetEnvironmentVariable("WEBDEV_WORKSPACE_FOLDER");
        
        if (string.IsNullOrEmpty(sectionName))
        {
            AnsiConsole.MarkupLine("[red]No section specified.[/]");

            return 0;
        }
        
        foreach (KeyValuePair<string, TaskEntryConfiguration> entry in _tasksConfig.Tasks)
        {
            if (settings.IsNotMain && entry.Value.OnlyMain)
            {
                continue;
            }

            var shownRunningCommands = false;
            
            if (sectionName == "init" && entry.Value.Init.Count > 0)
            {
                AnsiConsole.MarkupLine("[green]Running commands for task: " + entry.Value.Name + "[/]");
                shownRunningCommands = true;
                
                AnsiConsole.MarkupLine("[green]Running init commands[/]");
                
                foreach (string cmd in entry.Value.Init)
                {
                    _debugOutputHelper.WriteInfoOutput("Running init command: " + cmd, this);
                    _execCommand.ExecWithDirectOutput(cmd, false, true);
                }
            }
            
            if (sectionName == "create" && entry.Value.Create.Count > 0)
            {
                if (!shownRunningCommands)
                {
                    AnsiConsole.MarkupLine("[green]Running commands for task: " + entry.Value.Name + "[/]");
                    shownRunningCommands = true;
                }
                
                if (!File.Exists(_pathHelper.GetWorkspacePath(_environmentHelper.IsRunningInDevContainer()) + "/.devcontainer/.createDoneLock"))
                {
                    AnsiConsole.MarkupLine("[green]Running create commands[/]");
                
                    foreach (string cmd in entry.Value.Create)
                    {
                        _debugOutputHelper.WriteInfoOutput("Running create command: " + cmd, this);
                        
                        _execCommand.ExecWithDirectOutput(cmd, false, true);
                    }
                }
                else
                {
                    AnsiConsole.MarkupLine("[red]Create commands already executed. Skipping...[/]");
                }
                
            }
                      
            if (sectionName == "start" && entry.Value.Start.Count > 0)
            {
                if (!shownRunningCommands)
                {
                    AnsiConsole.MarkupLine("[green]Running commands for task: " + entry.Value.Name + "[/]");
                }
                
                AnsiConsole.MarkupLine("[green]Running start commands[/]");

                foreach (string cmd in entry.Value.Start)
                {
                    _debugOutputHelper.WriteInfoOutput("Running start command: " + cmd, this);
                    
                    _execCommand.ExecWithDirectOutput(cmd, false, true);
                }
            }
        }

        if (sectionName == "create")
        {
            using (File.Create(_pathHelper.GetWorkspacePath(_environmentHelper.IsRunningInDevContainer()) + "/.devcontainer/.createDoneLock")) { }
        }

        _debugOutputHelper.WriteInfoOutput(
            $"RunTasksCommand fan-out check: section='{sectionName}', isNotMain={settings.IsNotMain}, IsMainWorkspace={PathHelper.IsMainWorkspace}, workspacesCount={_workspacesConfig.Workspaces.Count} ({string.Join(", ", _workspacesConfig.Workspaces.Keys)})",
            this);

        if (_workspacesConfig.Workspaces.Count <= 1)
        {
            _debugOutputHelper.WriteInfoOutput("Stopping workspace fan-out: only 1 or fewer workspaces configured.", this);
            return 0;
        }

        if (settings.IsNotMain)
        {
            _debugOutputHelper.WriteInfoOutput("Stopping workspace fan-out: running with --not-main.", this);
            return 0;
        }

        // Fail early if any non-main workspace has an invalid config before fan-out
        if (!_workspaceHelper.ValidateWorkspaceConfigurations())
        {
            _debugOutputHelper.WriteErrorOutput("Stopping workspace fan-out: ValidateWorkspaceConfigurations() returned false.", this);
            return 1;
        }
        
        var commands = new List<string>();
        var mainWorkspaceRoot = _pathHelper.GetWorkspacePath(_environmentHelper.IsRunningInDevContainer());
        _debugOutputHelper.WriteInfoOutput($"Main workspace root: '{mainWorkspaceRoot}', WorkspaceFolder config: '{_generalConfig.WorkspaceFolder}'", this);

        foreach (KeyValuePair<string, WorkspaceEntryConfiguration> workspace in _workspacesConfig.Workspaces)
        {
            if (workspace.Key == "main") continue;

            var folder = string.IsNullOrWhiteSpace(workspace.Value.Folder) ? workspace.Key : workspace.Value.Folder;
            var targetDir = (folder.StartsWith("./", StringComparison.Ordinal) || folder.StartsWith("../", StringComparison.Ordinal))
                ? Path.GetFullPath(Path.Combine(mainWorkspaceRoot, folder))
                : Path.GetFullPath(Path.Combine(mainWorkspaceRoot, _generalConfig.WorkspaceFolder, folder));

            var exists = Directory.Exists(targetDir);
            _debugOutputHelper.WriteInfoOutput(
                $"Workspace '{workspace.Key}': mode={workspace.Value.Mode}, configuredFolder='{workspace.Value.Folder}', resolvedDir='{targetDir}', exists={exists}",
                this);

            if (!exists)
            {
                AnsiConsole.MarkupLine($"[yellow]Warning:[/] Workspace directory '{Markup.Escape(targetDir)}' does not exist, skipping tasks for '{Markup.Escape(workspace.Key)}'.");
                continue;
            }

            // webdev.sh runs this line in the shell that invoked webdev. $ORIG_DIR is that
            // shell's start directory (the project folder on the host), not the container path.
            var relativeDir = Path.GetRelativePath(mainWorkspaceRoot, targetDir).Replace('\\', '/');
            var workspaceCommands = new List<string>
            {
                $"cd \"$ORIG_DIR/{relativeDir}\""
            };

            if (sectionName == "init")
            {
                // Make sure we process the secrets for each workspace (the argument --not-main is needed to avoid recursion in the webdev.sh script)
                workspaceCommands.Add(Program.ApplicationName + " secrets load --no-header --not-main");
            }
            
            // Run the tasks for the workspace
            workspaceCommands.Add(Program.ApplicationName + " tasks " + sectionName + " --not-main --no-header");

            commands.Add(string.Join(" && ", workspaceCommands));
        }

        if (commands.Count > 0)
        {
            var applicationDir = AppDomain.CurrentDomain.BaseDirectory;
            var tasksFile = applicationDir + ".workspaces_tasks";
            _debugOutputHelper.WriteInfoOutput($"Writing {commands.Count} workspace task line(s) to '{tasksFile}':\n  " + string.Join("\n  ", commands), this);
            File.WriteAllLines(tasksFile, commands);
        }
        else
        {
            _debugOutputHelper.WriteWarningOutput("No workspace task commands generated; .workspaces_tasks was not written.", this);
        }

        return 0;
    }
}