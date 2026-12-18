using System;
using System.IO;
using WebDev.Tool.Helper.Docker;
using WebDev.Tool.Helper.Proxy;
using Spectre.Console;
using Spectre.Console.Cli;
using WebDev.Tool.Helper.Internal;

namespace WebDev.Tool.Commands.Services
{
    internal class StopServicesCommand(IDebugOutputHelper _debugOutputHelper, IDockerComposeHelper _dockerComposeHelper, IDockerHelper _dockerHelper, ITraefikHelper _traefikHelper) : Command<StopServicesCommand.Settings>
    {
        public class Settings : LogCommandSettings
        {
        }

        public override int Execute(CommandContext context, Settings settings)
        {
            _debugOutputHelper.WriteInfoOutput("Executing StopServicesCommand", this);
            
            if (!File.Exists(_dockerComposeHelper.GetFile())) {
                AnsiConsole.MarkupLine($"[red]{_dockerComposeHelper.GetFile()} not found[/]");

                return 0;
            }

            var applicationDir = AppDomain.CurrentDomain.BaseDirectory;
            var projectName = _dockerHelper.GetProjectName();

            _traefikHelper.RemoveProjectTraefikConfig(projectName, settings.Debug);
            _traefikHelper.StopGlobalTraefikIfUnused(projectName, settings.Debug);
            File.WriteAllText(applicationDir + ".services_stop", "-f " + _dockerComposeHelper.GetFile() + " -p " + projectName + " stop");

            return 0;
        }
    }   
}
