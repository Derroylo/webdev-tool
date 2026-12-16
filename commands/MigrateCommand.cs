using System.ComponentModel;
using Spectre.Console.Cli;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Migration;

namespace WebDev.Tool.Commands;

internal class MigrateCommand(
    IDebugOutputHelper _debugOutputHelper,
    IMigrationHelper _migrationHelper) : Command<MigrateCommand.Settings>
{
    public class Settings : LogCommandSettings
    {
        [CommandOption("--dry-run")]
        [Description("Show planned migration changes without modifying any files")]
        [DefaultValue(false)]
        public bool DryRun { get; set; }
    }

    public override int Execute(CommandContext context, Settings settings)
    {
        _debugOutputHelper.WriteInfoOutput("Executing MigrateCommand", this);
        return _migrationHelper.RunMigrations(settings.DryRun, settings.Debug) ? 0 : 1;
    }
}
