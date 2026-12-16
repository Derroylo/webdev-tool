using System;
using System.IO;
using System.Collections.Generic;
using WebDev.Tool.Classes;
using System.Text.RegularExpressions;
using Spectre.Console;
using WebDev.Tool.Helper.Internal.Config.Sections;

namespace WebDev.Tool.Helper.Internal
{
    public partial class CustomCommandsLoader(ShellScriptConfig _shellScriptConfig, WorkspacesConfig _workspacesConfig, GeneralConfig _generalConfig, IPathHelper _pathHelper, IEnvironmentHelper _environmentHelper)
    {
        // All webdev tags start with this prefix, lines without it can be skipped
        private const string TagPrefix = "# webDev";

        [GeneratedRegex(@"\# webDevCommand: ([a-zA-Z0-9-_]+)")]
        private static partial Regex CommandTagRegex();

        [GeneratedRegex(@"\# webDevDescription: ([a-zA-Z0-9-_ ,]+)")]
        private static partial Regex DescriptionTagRegex();

        [GeneratedRegex(@"\# webDevBranch: ([a-zA-Z0-9-_]+)")]
        private static partial Regex BranchTagRegex();

        [GeneratedRegex(@"\# webDevBranchDescription: ([a-zA-Z0-9-_ ,]+)")]
        private static partial Regex BranchDescriptionTagRegex();

        [GeneratedRegex(@"\# webDevEnv: ([a-zA-Z0-9-_]+)")]
        private static partial Regex EnvTagRegex();

        [GeneratedRegex(@"\# webDevArgument: ([a-zA-Z0-9-_ ,]+)")]
        private static partial Regex ArgumentTagRegex();

        public Dictionary<string, CustomBranch> Load()
        {           
            var scripts = SearchForShellScripts(".devcontainer/scripts");

            if (_shellScriptConfig.AdditionalDirectories.Count > 0) {
                foreach (string folder in _shellScriptConfig.AdditionalDirectories) {
                    scripts = SearchForShellScripts(folder, scripts);
                }
            }
            
            // Load additional commands from other workspaces
            if (_workspacesConfig.Workspaces.Count > 0) {
                var workspacePath = _pathHelper.GetWorkspacePath(_environmentHelper.IsRunningInDevContainer());
                
                foreach (var workspace in _workspacesConfig.Workspaces) {
                    if (!Directory.Exists(Path.Combine(workspacePath, _generalConfig.WorkspaceFolder, workspace.Value.Folder, ".devcontainer", "scripts")))
                    {
                        continue;
                    }
                    
                    scripts = SearchForShellScripts(Path.Combine(workspacePath, _generalConfig.WorkspaceFolder, workspace.Value.Folder, ".devcontainer", "scripts"), scripts, Path.Combine(workspacePath, _generalConfig.WorkspaceFolder, workspace.Value.Folder));
                }
            }
            
            return scripts;
        }

        private Dictionary<string, CustomBranch> SearchForShellScripts(string folder, Dictionary<string, CustomBranch> commands = null, string workspaceFolder = null)
        {
            if (commands == null) {
                var defaultBranch = new CustomBranch("default");
                commands = new()
                {
                    // Add the default branch (commands that have no specified branch)
                    { defaultBranch.Name, defaultBranch }
                };
            }

            if (!Directory.Exists(folder)) {
                return commands;
            }

            string[] files = Directory.GetFiles(folder, "*.sh");
            foreach (string file in files) {
                var shellScriptSettings = ProcessShellScript(file);
                
                if (shellScriptSettings == null) {
                    continue;
                }

                var newCustomCommand = new CustomCommand(shellScriptSettings.Command, file, shellScriptSettings.Description, shellScriptSettings.Arguments, workspaceFolder, shellScriptSettings.Env);

                if (shellScriptSettings.Branch != string.Empty) {
                    if (commands.TryGetValue(shellScriptSettings.Branch, out CustomBranch customBranch)) {
                        customBranch.Commands.Add(newCustomCommand);
                    } else {
                        var newBranch = new CustomBranch(shellScriptSettings.Branch, shellScriptSettings.BranchDescription);
                        newBranch.Commands.Add(newCustomCommand);

                        commands.Add(newBranch.Name, newBranch);
                    }
                } else {
                    commands["default"].Commands.Add(newCustomCommand);
                }
            }

            // Check for subdirectories
            string [] subDirectories = Directory.GetDirectories(folder);
            foreach(string subdirectory in subDirectories) {
                commands = SearchForShellScripts(subdirectory, commands, workspaceFolder);
            }
            
            return commands;
        }

        private ShellScriptSettings ProcessShellScript(string fileWithPath)
        {
            string command = string.Empty;
            string description = string.Empty;
            string branch = string.Empty;
            string branchDescription = string.Empty;
            string env = string.Empty;
            List<string> args = new();

            // Stream the file and run each tag regex once per matching line
            foreach (string line in File.ReadLines(fileWithPath)) {
                if (!line.Contains(TagPrefix, StringComparison.Ordinal)) {
                    continue;
                }

                Match match = CommandTagRegex().Match(line);
                if (match.Success) {
                    command = match.Groups[1].Value;
                }

                match = DescriptionTagRegex().Match(line);
                if (match.Success) {
                    description = match.Groups[1].Value;
                }

                match = BranchTagRegex().Match(line);
                if (match.Success) {
                    branch = match.Groups[1].Value;
                }

                match = BranchDescriptionTagRegex().Match(line);
                if (match.Success) {
                    branchDescription = match.Groups[1].Value;
                }

                match = ArgumentTagRegex().Match(line);
                if (match.Success) {
                    args.Add(match.Groups[1].Value);
                }

                match = EnvTagRegex().Match(line);
                if (match.Success) {
                    env = match.Groups[1].Value;
                }
            }

            return command != string.Empty ? new ShellScriptSettings(command, description, branch, branchDescription, args, env) : null;
        }
    }
}
