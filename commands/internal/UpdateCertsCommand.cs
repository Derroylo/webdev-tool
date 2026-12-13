using Spectre.Console;
using Spectre.Console.Cli;
using WebDev.Tool.Helper.Proxy;
using WebDev.Tool.Helper.Internal;

namespace WebDev.Tool.Commands.Info;

internal class UpdateCertsCommand(
    ITraefikHelper _traefikHelper,
    IDebugOutputHelper _debugOutputHelper
) : Command<UpdateCertsCommand.Settings>
{
    public class Settings : LogCommandSettings
    {
    }

    public override int Execute(CommandContext context, Settings settings)
    {
        _debugOutputHelper.WriteInfoOutput("Executing UpdateCertsCommand", this);

        bool recreateRootCa = false;

        if (_traefikHelper.RootCaExists())
        {
            AnsiConsole.MarkupLine("[yellow]Warning: Recreating the root CA certificate means all existing certificates signed by it will need to be recreated as well.[/]");
            recreateRootCa = AnsiConsole.Confirm("The root CA certificate already exists. Do you want to recreate it too?", false);
        }

        if (!_traefikHelper.RecreateCertificates(recreateRootCa))
        {
            AnsiConsole.MarkupLine("[red]Failed to recreate the certificates[/]");
            return 1;
        }

        AnsiConsole.MarkupLine("[green]The certificates have been successfully recreated[/]");

        return 0;
    }
}
