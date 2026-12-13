using System;
using System.ComponentModel;
using System.IO;
using Spectre.Console;
using Spectre.Console.Cli;
using WebDev.Tool.Helper.DevContainer;
using WebDev.Tool.Helper.Docker;
using WebDev.Tool.Helper.Internal;

namespace WebDev.Tool.Commands.Terminal;

internal class OpenDevcontainerTerminalCommand(
    IDebugOutputHelper _debugOutputHelper,
    IDevContainerHelper _devContainerHelper,
    IDockerHelper _dockerHelper) : Command<OpenDevcontainerTerminalCommand.Settings>
{
    public class Settings : LogCommandSettings
    {
        [CommandArgument(0, "[service]")]
        [Description("Optional service name to connect to (defaults to the main devcontainer)")]
        public string Service { get; set; }
    }

    public override int Execute(CommandContext context, Settings settings)
    {
        _debugOutputHelper.WriteInfoOutput("Executing OpenDevcontainerTerminalCommand", this);

        var applicationDir = AppDomain.CurrentDomain.BaseDirectory;

        if (string.IsNullOrWhiteSpace(settings.Service) ||
            string.Equals(settings.Service, "devcontainer", StringComparison.OrdinalIgnoreCase))
        {
            // Get the container id of the running devcontainer
            var containerId = _devContainerHelper.GetDevContainerId();

            if (string.IsNullOrEmpty(containerId))
            {
                AnsiConsole.MarkupLine("[red]No running devcontainer found.[/]");

                return 1;
            }

            File.WriteAllText(applicationDir + ".terminal", $"{containerId} /var/www/html");

            return 0;
        }

        // Get the container id of the running service
        var serviceContainerId = _dockerHelper.GetRunningServiceContainerId(settings.Service);

        if (string.IsNullOrEmpty(serviceContainerId))
        {
            AnsiConsole.MarkupLine($"[red]No running container found for service '{Markup.Escape(settings.Service)}'.[/]");

            return 1;
        }

        File.WriteAllText(applicationDir + ".terminal", serviceContainerId);

        return 0;
    }
}