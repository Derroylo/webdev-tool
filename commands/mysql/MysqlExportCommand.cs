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

internal class MysqlExportCommand(
    IDebugOutputHelper _debugOutputHelper,
    IDockerComposeHelper _dockerComposeHelper,
    IDockerHelper _dockerHelper,
    IMysqlHelper _mysqlHelper) : Command<MysqlExportCommand.Settings>
{
    public class Settings : LogCommandSettings
    {
        [CommandArgument(0, "[File]")]
        [Description("Output file path (.sql or .sql.gz). Defaults to ./<service>-<timestamp>.sql.gz")]
        [DefaultValue("")]
        public string File { get; set; }

        [CommandOption("-s|--service <SERVICE>")]
        [Description("The database service name from docker-compose.yml")]
        [DefaultValue("")]
        public string Service { get; set; }

        [CommandOption("-d|--database <DATABASE>")]
        [Description("Specific database to export (defaults to all non-system databases)")]
        [DefaultValue("")]
        public string Database { get; set; }

        [CommandOption("--no-compress")]
        [Description("Write uncompressed .sql output instead of .sql.gz")]
        [DefaultValue(false)]
        public bool NoCompress { get; set; }
    }

    public override int Execute(CommandContext context, Settings settings)
    {
        _debugOutputHelper.WriteInfoOutput("Executing MysqlExportCommand", this);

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
                        .Title("Which [green]database service[/] do you want to export?")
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

        var compress = !settings.NoCompress;
        string outputPath;
        if (string.IsNullOrWhiteSpace(settings.File))
        {
            var ext = compress ? ".sql.gz" : ".sql";
            var fileName = $"{service}-{DateTime.Now:yyyyMMdd-HHmmss}{ext}";
            outputPath = Path.Combine(Directory.GetCurrentDirectory(), fileName);
        }
        else
        {
            outputPath = Path.GetFullPath(settings.File);
            if (outputPath.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            {
                compress = false;
            }
            else if (outputPath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            {
                compress = true;
            }
        }

        var database = string.IsNullOrWhiteSpace(settings.Database) ? null : settings.Database;
        AnsiConsole.MarkupLine($"[blue]Exporting database from service '{Markup.Escape(service)}' to '{Markup.Escape(outputPath)}'...[/]");

        if (!_mysqlHelper.ExportDatabase(containerId, outputPath, database, compress, settings.Debug))
        {
            return 1;
        }

        AnsiConsole.MarkupLine($"[green]Database exported successfully to {Markup.Escape(outputPath)}[/]");
        return 0;
    }
}
