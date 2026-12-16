using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Spectre.Console;
using Spectre.Console.Cli;
using WebDev.Tool.Helper.Docker;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Mysql;

namespace WebDev.Tool.Commands.Mysql;

internal class MysqlImportCommand(
    IDebugOutputHelper _debugOutputHelper,
    IDockerComposeHelper _dockerComposeHelper,
    IDockerHelper _dockerHelper,
    IMysqlHelper _mysqlHelper) : Command<MysqlImportCommand.Settings>
{
    public class Settings : LogCommandSettings
    {
        [CommandArgument(0, "<File>")]
        [Description("Path to the .sql or .sql.gz file to import")]
        public string File { get; set; }

        [CommandOption("-s|--service <SERVICE>")]
        [Description("The database service name from docker-compose.yml")]
        [DefaultValue("")]
        public string Service { get; set; }

        [CommandOption("-d|--database <DATABASE>")]
        [Description("Target database name (optional if the dump contains CREATE/USE statements)")]
        [DefaultValue("")]
        public string Database { get; set; }

        [CommandOption("-f|--force")]
        [Description("Skip confirmation prompt")]
        [DefaultValue(false)]
        public bool Force { get; set; }
    }

    public override int Execute(CommandContext context, Settings settings)
    {
        _debugOutputHelper.WriteInfoOutput("Executing MysqlImportCommand", this);

        var inputPath = Path.GetFullPath(settings.File);
        if (!File.Exists(inputPath))
        {
            AnsiConsole.MarkupLine($"[red]File not found: {Markup.Escape(inputPath)}[/]");
            return 1;
        }

        var composeFile = _dockerComposeHelper.GetFile();
        var dbServices = _mysqlHelper.GetDatabaseServices(composeFile);
        if (dbServices.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]No MySQL/MariaDB service found in docker-compose.yml[/]");
            return 1;
        }

        var service = settings.Service;
        if (string.IsNullOrWhiteSpace(service))
        {
            service = dbServices.Count == 1
                ? dbServices[0]
                : AnsiConsole.Prompt(
                    new SelectionPrompt<string>()
                        .Title("Which [green]database service[/] do you want to import into?")
                        .AddChoices(dbServices));
        }
        else if (!dbServices.Contains(service, StringComparer.OrdinalIgnoreCase))
        {
            AnsiConsole.MarkupLine($"[red]Database service '{Markup.Escape(service)}' not found in docker-compose.yml.[/]");
            return 1;
        }

        var projectName = _dockerHelper.GetProjectName();
        var containerId = _mysqlHelper.FindContainerId(projectName, service);
        if (string.IsNullOrEmpty(containerId))
        {
            AnsiConsole.MarkupLine($"[red]No container found for service '{Markup.Escape(service)}' in project '{Markup.Escape(projectName)}'.[/]");
            return 1;
        }

        if (!settings.Force && !AnsiConsole.Confirm($"Import '{Markup.Escape(Path.GetFileName(inputPath))}' into service '{Markup.Escape(service)}'? Existing data may be overwritten.", false))
        {
            return 0;
        }

        var database = string.IsNullOrWhiteSpace(settings.Database) ? null : settings.Database;
        AnsiConsole.MarkupLine($"[blue]Importing '{Markup.Escape(inputPath)}' into service '{Markup.Escape(service)}'...[/]");

        if (!_mysqlHelper.ImportDatabase(containerId, inputPath, database, settings.Debug))
        {
            return 1;
        }

        AnsiConsole.MarkupLine($"[green]Database imported successfully into service '{Markup.Escape(service)}'.[/]");
        return 0;
    }
}
