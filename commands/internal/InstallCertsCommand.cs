using Spectre.Console.Cli;
using WebDev.Tool.Helper.Proxy;
using WebDev.Tool.Helper.Internal;

namespace WebDev.Tool.Commands.Info;

internal class InstallCertsCommand(
    ITraefikHelper _traefikHelper,
    IDebugOutputHelper _debugOutputHelper
) : Command<InstallCertsCommand.Settings>
{
    public class Settings : LogCommandSettings
    {
    }

    public override int Execute(CommandContext context, Settings settings)
    {
        _debugOutputHelper.WriteInfoOutput("Executing InstallCertsCommand", this);

        return _traefikHelper.InstallRootCa() ? 0 : 1;
    }
}
