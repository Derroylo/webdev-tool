using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using WebDev.Tool.Helper.Docker;
using WebDev.Tool.Helper.Proxy;
using WebDev.Tool.Helper.Secrets;
using WebDev.Tool.Helper.Workspaces;
using WebDev.Tool.Helper.Internal;

namespace WebDev.Tool.Commands.Workspaces;

internal class OnInitWorkspacesCommand(
    IDebugOutputHelper _debugOutputHelper,
    ITraefikHelper _traefikHelper,
    IDockerHelper _dockerHelper,
    IWorkspaceHelper _workspaceHelper,
    ISecretsLoader _secretsLoader
): Command<OnInitWorkspacesCommand.Settings>
{
    public class Settings : LogCommandSettings
    {
    }
    
    public override int Execute(CommandContext context, Settings settings)
    {
        _debugOutputHelper.WriteInfoOutput("Executing OnInitWorkspacesCommand", this);
        
        if (!_workspaceHelper.ValidateWorkspaces())
        {
            return FailStep("workspace validation", settings.Debug);
        }

        if (!_dockerHelper.ValidateComposeProjectConfig())
        {
            return FailStep("Docker Compose project config validation", settings.Debug);
        }
       
        if (!_traefikHelper.CreateTraefikConfig(settings.Debug))
        {
            return FailStep("Traefik configuration", settings.Debug);
        }
        
        // Load secrets
        if (!_secretsLoader.LoadEnvVarSecrets())
        {
            return FailStep("loading environment variable secrets", settings.Debug);
        }

        if (!_secretsLoader.LoadFileSecrets())
        {
            return FailStep("loading file secrets", settings.Debug);
        }

        // Stop other devcontainers and global Traefik only for legacy projects with their own per-project Traefik (ports 80/443)
        if (!_traefikHelper.UsesGlobalTraefik())
        {
            if (!_traefikHelper.StopGlobalTraefik(settings.Debug))
            {
                return FailStep("stopping global Traefik", settings.Debug);
            }

            var runningContainers = _dockerHelper.GetRunningDevContainers();
            if (runningContainers.Count > 0)
            {
                foreach (var container in runningContainers)
                {
                    _dockerHelper.StopContainer(container);
                }
            }
        }
        
        if (!_workspaceHelper.PrepareWorkspaces())
        {
            return FailStep("preparing workspaces and vhost files", settings.Debug);
        }

        return 0;
    }

    private static int FailStep(string stepName, bool debug)
    {
        AnsiConsole.MarkupLine($"[red]Workspace initialization failed during '{Markup.Escape(stepName)}'.[/]");
        if (!debug)
        {
            AnsiConsole.MarkupLine("[orange3]Run 'webdev workspaces-on-init --debug' for more details.[/]");
        }

        return 1;
    }
}