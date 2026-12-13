using System.ComponentModel;
using WebDev.Tool.Helper.Internal;
using Spectre.Console;
using Spectre.Console.Cli;

namespace WebDev.Tool.Commands
{
    class SelfUpdateCommand(IDebugOutputHelper _debugOutputHelper, IUpdateHelper _updateHelper) : Command<SelfUpdateCommand.Settings>
    {
        public class Settings : LogCommandSettings
        {
            [CommandOption("--beta")]
            [Description("Install or update the beta channel (~/webdev/channel/beta)")]
            public bool Beta { get; set; }
        }

        public override int Execute(CommandContext context, Settings settings)
        {
            _debugOutputHelper.WriteInfoOutput("Executing SelfUpdateCommand", this);

            bool? beta = settings.Beta ? true : null;

            // Force an update check
            var _ = _updateHelper.GetLatestVersion(true, beta).Result;

            if (!_updateHelper.IsUpdateAvailable(beta)) {
                AnsiConsole.MarkupLine("[red]You already have the latest version[/].");

                return 0;
            }

            AnsiConsole.WriteLine("Downloading the new release...");

            var res = _updateHelper.UpdateToLatestRelease(beta);

            if (!res.Result) {
                AnsiConsole.MarkupLine("[red]Failed to update the application.[/]");
            } else {
                AnsiConsole.MarkupLine("[green1]The application has been successfully updated to the latest version.[/]");
            }
            
            return 0;
        }
    }   
}