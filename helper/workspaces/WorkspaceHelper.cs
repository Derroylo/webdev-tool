using System;
using System.Collections.Generic;
using System.IO;
using Spectre.Console;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper.apache;
using WebDev.Tool.Helper.git;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;

namespace WebDev.Tool.Helper.Workspaces;

public class WorkspaceHelper(
    WorkspacesConfig _workspacesConfig,
    GeneralConfig _generalConfig,
    IDebugOutputHelper _debugOutputHelper,
    IGitHelper _gitHelper,
    IApacheHelper _apacheHelper,
    IPathHelper _pathHelper,
    IEnvironmentHelper _environmentHelper
) : IWorkspaceHelper
{
    public bool ValidateWorkspaces()
    {
        if (_workspacesConfig.Workspaces.Count == 0)
        {
            AnsiConsole.MarkupLine($"[red]At least one workspace needs to be defined in the config.[/]");

            return false;
        }

        _debugOutputHelper.WriteInfoOutput(
            $"Validating {_workspacesConfig.Workspaces.Count} workspace(s) from config: {string.Join(", ", _workspacesConfig.Workspaces.Keys)} (cwd='{Directory.GetCurrentDirectory()}', WorkspaceFolder='{_generalConfig.WorkspaceFolder}')",
            this);

        foreach (KeyValuePair<string, WorkspaceEntryConfiguration> workspace in _workspacesConfig.Workspaces)
        {
            if (workspace.Key == "main")
            {
                _debugOutputHelper.WriteInfoOutput("Skipping main workspace", this);
                continue;
            }
            
            var workspaceFolder = ResolveWorkspaceFolder(workspace);
            var fullWorkspaceFolder = Path.GetFullPath(workspaceFolder);

            _debugOutputHelper.WriteInfoOutput(
                $"Validating workspace '{workspace.Key}': mode={workspace.Value.Mode}, folder='{workspace.Value.Folder}', resolved='{workspaceFolder}', fullPath='{fullWorkspaceFolder}', exists={Directory.Exists(workspaceFolder)}, repo='{workspace.Value.Repository}'",
                this);

            if (!Directory.Exists(workspaceFolder) && workspace.Value.Repository == "")
            {
                AnsiConsole.MarkupLine("[red]Workspace: [bold yellow]{0}[/] is [red]invalid[/][/]", workspace.Key);
                AnsiConsole.MarkupLine("Reason: Workspace folder does not exist and no Repository was given: {0}", workspaceFolder);
                
                return false;
            }
            
            if (!Directory.Exists(workspaceFolder) && !string.IsNullOrEmpty(workspace.Value.Repository))
            {
                AnsiConsole.MarkupLine("Cloning repository {0} into {1}", workspace.Value.Repository, workspaceFolder);
                
                if (!_gitHelper.CloneRepository(workspace.Value.Repository, workspaceFolder))
                {
                    AnsiConsole.MarkupLine($"[red]Failed to clone repository:[/] {workspace.Value.Repository}");
                    
                    return false;
                }
            
                AnsiConsole.MarkupLine("[green]Repository cloned successfully![/]");

                if (!string.IsNullOrEmpty(workspace.Value.Branch))
                {
                    if (!_gitHelper.CheckoutBranch(workspaceFolder, workspace.Value.Branch))
                    {
                        AnsiConsole.MarkupLine($"[red]Failed to check out branch:[/] {workspace.Value.Branch}");
                        
                        return false;
                    }
                    
                    AnsiConsole.MarkupLine($"[green]Checked out branch:[/] {workspace.Value.Branch}");
                }
            }

            // This mode is not supported yet
            if (workspace.Value.Mode == WorkspaceMode.DevContainer)
            {
                throw new Exception("DevContainer workspaces are not supported yet.");
            }
            
            if (workspace.Value.Mode == WorkspaceMode.DevContainer && !File.Exists(workspaceFolder + ".devcontainer/devcontainer.json"))
            {
                AnsiConsole.MarkupLine("[red]Workspace: [bold yellow]{0}[/] is [red]invalid[/][/]", workspace.Key);
                AnsiConsole.MarkupLine("Reason: .devcontainer/devcontainer.json not found in the workspace folder {0}", workspaceFolder);
                
                return false;
            }
            
            _debugOutputHelper.WriteInfoOutput("Workspace: " + workspace.Key + " is valid", this);
        }

        return ValidateWorkspaceConfigurations();
    }

    public bool ValidateWorkspaceConfigurations()
    {
        if (_workspacesConfig.Workspaces.Count <= 1)
        {
            return true;
        }

        _debugOutputHelper.WriteInfoOutput("Validating workspace configuration files", this);

        foreach (KeyValuePair<string, WorkspaceEntryConfiguration> workspace in _workspacesConfig.Workspaces)
        {
            if (workspace.Key == "main")
            {
                continue;
            }

            var workspaceFolder = ResolveWorkspaceFolder(workspace);
            var configFilePath = Path.Combine(workspaceFolder, ".devcontainer", "webdev.yml");

            if (!File.Exists(configFilePath))
            {
                _debugOutputHelper.WriteInfoOutput(
                    "Workspace: " + workspace.Key + " has no config file at " + configFilePath + " - skipping",
                    this);

                continue;
            }

            if (!ConfigReader.TryValidateConfigFile(configFilePath, out var error))
            {
                AnsiConsole.MarkupLine(
                    "[red]Workspace: [bold yellow]{0}[/] has an [red]invalid[/] config file[/]",
                    workspace.Key);
                AnsiConsole.MarkupLine(
                    "Reason: Unable to parse {0}",
                    Markup.Escape(configFilePath));

                if (error != null)
                {
                    AnsiConsole.MarkupLine("[grey]{0}[/]", Markup.Escape(error.Message));
                    AnsiConsole.MarkupLine(
                        "[orange3]Append '--debug' to show more details[/]");
                }

                return false;
            }

            _debugOutputHelper.WriteInfoOutput(
                "Workspace config for " + workspace.Key + " is valid: " + configFilePath,
                this);
        }

        return true;
    }

    private string ResolveWorkspaceFolder(KeyValuePair<string, WorkspaceEntryConfiguration> workspace)
    {
        if (workspace.Value.Folder != "" &&
            (workspace.Value.Folder.StartsWith("./") || workspace.Value.Folder.StartsWith("../")))
        {
            return workspace.Value.Folder + "/";
        }

        if (workspace.Value.Folder == "")
        {
            workspace.Value.Folder = workspace.Key;
        }

        return _generalConfig.WorkspaceFolder + "/" + workspace.Value.Folder + "/";
    }
    
    public bool PrepareWorkspaces()
    {
        var applicationDir = AppDomain.CurrentDomain.BaseDirectory;
        var workspaces = new List<string>();
       
        if (_workspacesConfig.Workspaces.Count == 0)
        {
            AnsiConsole.MarkupLine($"[red]No workspaces defined in the config.[/]");

            return false;
        }
        
        foreach (KeyValuePair<string, WorkspaceEntryConfiguration> workspace in _workspacesConfig.Workspaces)
        {
            _debugOutputHelper.WriteInfoOutput("Preparing workspace: " + workspace.Key, this);
            
            if (workspace.Value.DisableWeb)
            {
                _debugOutputHelper.WriteInfoOutput("Workspace: " + workspace.Key + " is disabled", this);
                
                continue;
            }

            if (workspace.Key == "main")
            {
                // Add www subdomain to the main workspace, otherwise the vhost config will not be generated
                if (!workspace.Value.SubDomains.Contains("www"))
                {
                    workspace.Value.SubDomains.Add("www");
                }

                _debugOutputHelper.WriteInfoOutput("Creating vhost workspace for main workspace", this);

                if (!CreateVhostWorkspace(workspace.Key, workspace.Value, true))
                {
                    return false;
                }
                
                continue;
            }
            
            if (workspace.Value.Folder != "" &&
                (workspace.Value.Folder.StartsWith("./") || workspace.Value.Folder.StartsWith("../")))
            {
                // Not supported yet
                _debugOutputHelper.WriteWarningOutput("Using relative folder path for workspace: " + workspace.Key + " is not supported yet", this);
                // TODO: Create a symlink from the given folder to the workspace folder, otherwise the source code will not be available in the container
            }
            
            var workspaceFolder = _generalConfig.WorkspaceFolder + "/" + workspace.Value.Folder + "/";
           
            if (workspace.Value.Mode == WorkspaceMode.DevContainer)
            {
                _debugOutputHelper.WriteInfoOutput("Adding workspace: " + workspace.Key + " to the list of workspaces to start", this);
                
                workspaces.Add(workspaceFolder);
            }
            else
            {
                _debugOutputHelper.WriteInfoOutput("Creating vhost workspace for workspace: " + workspace.Key, this);
                
                if (!CreateVhostWorkspace(workspace.Key, workspace.Value))
                {
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(workspace.Value.SymLinkTarget))
            {
                CreateWorkspaceSymlink(workspace.Key, workspace.Value);
            }
        }

        if (workspaces.Count > 0)
        {
            _debugOutputHelper.WriteInfoOutput("Writing workspaces to start to file: " + applicationDir + ".workspaces_start: " + string.Join(", ", workspaces), this);
            
            File.WriteAllLines(applicationDir + ".workspaces_start", workspaces);
        }
        else
        {
            _debugOutputHelper.WriteInfoOutput("No DevContainer-mode workspaces to write to .workspaces_start (all non-main workspaces are in Vhost mode or disabled).", this);
        }
        
        return true;
    }

    private void CreateWorkspaceSymlink(string workspaceKey, WorkspaceEntryConfiguration workspace)
    {
        var workspacePath = _pathHelper.GetWorkspacePath(_environmentHelper.IsRunningInDevContainer());
        var mainDocRoot = _workspacesConfig.Workspaces.TryGetValue("main", out var mainWorkspace)
            ? mainWorkspace.DocRoot
            : "public";

        var projectDocRoot = Path.Combine(workspacePath, mainDocRoot);
        var target = workspace.SymLinkTarget.Trim().TrimStart('/', '\\');
        var symlinkPath = Path.Combine(projectDocRoot, target);
        var symlinkParentDir = Path.GetDirectoryName(symlinkPath);

        if (!string.IsNullOrEmpty(symlinkParentDir) && !Directory.Exists(symlinkParentDir))
        {
            Directory.CreateDirectory(symlinkParentDir);
        }

        var folder = string.IsNullOrEmpty(workspace.Folder) ? workspaceKey : workspace.Folder;
        var hasCustomSource = !string.IsNullOrWhiteSpace(workspace.SymLinkSource);
        var sourceSubPath = hasCustomSource ? workspace.SymLinkSource.Trim() : workspace.DocRoot;
        var sourcePath = Path.Combine(workspacePath, _generalConfig.WorkspaceFolder, folder, sourceSubPath);

        var linkTarget = hasCustomSource && Path.IsPathRooted(sourceSubPath)
            ? sourcePath
            : Path.GetRelativePath(symlinkParentDir ?? projectDocRoot, sourcePath);

        var existingLinkTarget = new DirectoryInfo(symlinkPath).LinkTarget ?? new FileInfo(symlinkPath).LinkTarget;
        if (existingLinkTarget != null)
        {
            if (existingLinkTarget == linkTarget)
            {
                _debugOutputHelper.WriteWarningOutput("Workspace symlink " + symlinkPath + " already exists. Skipping...", this);
                return;
            }

            if (Directory.Exists(symlinkPath))
            {
                Directory.Delete(symlinkPath);
            }
            else
            {
                File.Delete(symlinkPath);
            }
        }
        else if (Directory.Exists(symlinkPath) || File.Exists(symlinkPath))
        {
            _debugOutputHelper.WriteWarningOutput("Path " + symlinkPath + " already exists and is not a symlink. Skipping...", this);
            return;
        }

        try
        {
            Directory.CreateSymbolicLink(symlinkPath, linkTarget);
            _debugOutputHelper.WriteInfoOutput("Creating workspace symlink: " + symlinkPath + " -> " + linkTarget, this);
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Failed to create symlink for workspace {workspaceKey}: {ex.Message}[/]");
        }
    }

    private bool CreateVhostWorkspace(string workspaceKey, WorkspaceEntryConfiguration workspace, bool isMainWorkspace = false, bool isWwwSubdomain = false)
    {
        if (!isMainWorkspace && workspace.SubDomains.Count == 0)
        {
            _debugOutputHelper.WriteWarningOutput("Workspace '" + workspaceKey + "' has no subDomains configured - skipping vhost creation.", this);
            AnsiConsole.MarkupLine($"[yellow]Warning:[/] Workspace '[bold]{Markup.Escape(workspaceKey)}[/]' is in Vhost mode but has no 'subDomains' configured - skipping vhost file creation.");
            return true;
        }

        var vHostTemplate = """
            <VirtualHost *:8080>
              ServerName #WSSUDOMAIN##SUBDOMAIN#.#DOMAIN#

              ServerAdmin webmaster@localhost
              DocumentRoot #DOCROOT#

              <Directory "#DOCROOT#">
                  AllowOverride all
                  Require all granted
              </Directory>

              ErrorLog ${APACHE_LOG_DIR}/error.log
              CustomLog ${APACHE_LOG_DIR}/access.log combined
            </VirtualHost>
            """;
        
        vHostTemplate = vHostTemplate.Replace("#SUBDOMAIN#", _generalConfig.Proxy.SubDomain);
        vHostTemplate = vHostTemplate.Replace("#DOMAIN#", _generalConfig.Proxy.Domain);

        var workspacePath = _pathHelper.GetWorkspacePath(_environmentHelper.IsRunningInDevContainer());
        var vhostDir = Path.Combine(workspacePath, ".devcontainer", "vhost");

        foreach (var subDomain in workspace.SubDomains)
        {
            var vHostConfig = vHostTemplate;
            var configFileName = subDomain + ".conf";

            if (!isMainWorkspace)
            {
                vHostConfig = vHostConfig.Replace("#WSSUDOMAIN#", subDomain + ".");
                vHostConfig = vHostConfig.Replace("#DOCROOT#", Path.Combine("/var/www/html/", _generalConfig.WorkspaceFolder, workspace.Folder, workspace.DocRoot));
            }
            else
            {
                if (isWwwSubdomain)
                {
                    vHostConfig    = vHostConfig.Replace("#WSSUDOMAIN#", "www.");
                    configFileName = "www_main.conf";
                }
                else
                {
                    vHostConfig    = vHostConfig.Replace("#WSSUDOMAIN#", "");
                    configFileName = "main.conf";
                }
                
                vHostConfig = vHostConfig.Replace("#DOCROOT#", Path.Combine("/var/www/html/", workspace.DocRoot));
            }

            var vhostFilePath = Path.Combine(vhostDir, configFileName);

            try
            {
                if (!Directory.Exists(vhostDir))
                {
                    _debugOutputHelper.WriteInfoOutput("Creating vhost directory: " + vhostDir, this);
                    
                    Directory.CreateDirectory(vhostDir);
                }
                
                _debugOutputHelper.WriteInfoOutput("Writing vhost config file: " + vhostFilePath + ": " + vHostConfig, this);
                
                File.WriteAllText(vhostFilePath, vHostConfig);
            }
            catch (Exception ex)
            {
                _debugOutputHelper.WriteErrorOutput("Failed to write vhost config file " + vhostFilePath + ": " + ex.Message, this);
                AnsiConsole.MarkupLine($"[red]Failed to write vhost config file '{Markup.Escape(vhostFilePath)}': {Markup.Escape(ex.Message)}[/]");
                return false;
            }
        }

        return true;
    }

    public void EnableVhostConfigurations()
    {
        // Create symlinks for each entry in the vhost directory(.devcontainer/vhost) to the Apache configuration directory
        var workspacePath = _pathHelper.GetWorkspacePath();
        var vhostDir = Path.Combine(workspacePath, ".devcontainer", "vhost");
        
        if (!Directory.Exists(vhostDir))
        {
            _debugOutputHelper.WriteErrorOutput("Vhost directory does not exist: " + vhostDir, this);
            AnsiConsole.MarkupLine($"[yellow]Warning:[/] Vhost directory does not exist: [grey]{Markup.Escape(vhostDir)}[/]");
            AnsiConsole.MarkupLine("[grey]Make sure 'webdev workspaces-on-init' ran successfully on the host (run 'webdev workspaces-on-init --debug' on the host to diagnose).[/]");

            return;
        }
        
        var vhostFiles = Directory.GetFiles(vhostDir, "*.conf");
        if (vhostFiles.Length == 0)
        {
            _debugOutputHelper.WriteWarningOutput("No vhost configuration files found in: " + vhostDir, this);
            AnsiConsole.MarkupLine($"[yellow]Warning:[/] No vhost configuration files (*.conf) found in [grey]{Markup.Escape(vhostDir)}[/].");
            AnsiConsole.MarkupLine("[grey]Run 'webdev workspaces-on-init --debug' on the host to see why no vhost files were generated.[/]");

            return;
        }

        var apacheVhostDir = "/etc/apache2/sites-available/";
        foreach (var file in vhostFiles)
        {
            var fileName = Path.GetFileName(file);
            var symlinkPath = Path.Combine(apacheVhostDir, fileName);

            if (File.Exists(symlinkPath))
            {
                _debugOutputHelper.WriteWarningOutput("Symlink " + fileName + " already exists. Skipping...", this);

                continue;
            }

            try
            {
                File.CreateSymbolicLink(symlinkPath, file);

                _debugOutputHelper.WriteInfoOutput("Creating symlink: " + symlinkPath + " -> " + file, this);
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"[red]Failed to create symlink for {fileName}: {ex.Message}[/]");
            }

            // Enable the site configuration
            _apacheHelper.EnableVhost(Path.GetFileNameWithoutExtension(file));
        }

        // Make sure the following line is in the Apache configuration file:
        var apacheConfigFile = "/etc/apache2/apache2.conf";
        if (!File.Exists(apacheConfigFile))
        {
            AnsiConsole.MarkupLine($"[red]Apache configuration file does not exist: {apacheConfigFile}[/]");
            
            return;
        }
        
        var configContent = File.ReadAllText(apacheConfigFile);
        if (!configContent.Contains("IncludeOptional /etc/apache2/sites-enabled/*.conf"))
        {
            configContent += "\nIncludeOptional /etc/apache2/sites-enabled/*.conf\n";
            File.WriteAllText(apacheConfigFile, configContent);

            _debugOutputHelper.WriteInfoOutput("Added IncludeOptional directive to " + apacheConfigFile, this);
        }
        else
        {
            _debugOutputHelper.WriteWarningOutput("IncludeOptional directive already exists in " + apacheConfigFile, this);
        }
        
        // Make sure that the default config is disabled
        _apacheHelper.DisableVhost("000-default");
    }
}