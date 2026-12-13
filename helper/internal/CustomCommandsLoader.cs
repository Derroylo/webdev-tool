using System.IO;
using System.Collections.Generic;
using WebDev.Tool.Classes;
using System.Text.RegularExpressions;
using Spectre.Console;
using WebDev.Tool.Helper.Internal.Config.Sections;

namespace WebDev.Tool.Helper.Internal
{
    public class CustomCommandsLoader(ShellScriptConfig _shellScriptConfig, WorkspacesConfig _workspacesConfig, GeneralConfig _generalConfig, IPathHelper _pathHelper, IEnvironmentHelper _environmentHelper)
    {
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

                var newCustomCommand = new CustomCommand(shellScriptSettings.Command, file, shellScriptSettings.Description, shellScriptSettings.Arguments, workspaceFolder);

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
            string[] lines = File.ReadAllLines(fileWithPath);

            string command = string.Empty;
            string description = string.Empty;
            string branch = string.Empty;
            string branchDescription = string.Empty;
            string env = string.Empty;
            List<string> args = new();

            string commandPattern =  @"\# webDevCommand: ([a-zA-Z0-9-_]+)";
            string descriptionPattern =  @"\# webDevDescription: ([a-zA-Z0-9-_ ,]+)";
            string branchPattern =  @"\# webDevBranch: ([a-zA-Z0-9-_]+)";
            string branchDescriptionPattern =  @"\# webDevBranchDescription: ([a-zA-Z0-9-_ ,]+)";
            string envPattern =  @"\# webDevEnv: ([a-zA-Z0-9-_]+)";
            string argsPattern =  @"\# webDevArgument: ([a-zA-Z0-9-_ ,]+)";

            Regex commandRegex = new(commandPattern);
            Regex descriptionRegex = new(descriptionPattern);
            Regex branchRegex = new(branchPattern);
            Regex branchDescriptionRegex = new(branchDescriptionPattern);
            Regex argsRegex = new(argsPattern);
            Regex envRegex = new(envPattern);

            foreach (string line in lines) {
                if (commandRegex.IsMatch(line)) {
                    Match match = commandRegex.Match(line);

                    command = match.Groups[1].Value;
                }

                if (descriptionRegex.IsMatch(line)) {
                    Match match = descriptionRegex.Match(line);

                    description = match.Groups[1].Value;
                }

                if (branchRegex.IsMatch(line)) {
                    Match match = branchRegex.Match(line);

                    branch = match.Groups[1].Value;
                }

                if (branchDescriptionRegex.IsMatch(line)) {
                    Match match = branchDescriptionRegex.Match(line);

                    branchDescription = match.Groups[1].Value;
                }

                if (argsRegex.IsMatch(line)) {
                    Match match = argsRegex.Match(line);
                    args.Add(match.Groups[1].Value);
                }

                if (envRegex.IsMatch(line)) {
                    Match match = envRegex.Match(line);
                    env = match.Groups[1].Value;
                }
            }

            return command != string.Empty ? new ShellScriptSettings(command, description, branch, branchDescription, args, env) : null;
        }
    }
}
