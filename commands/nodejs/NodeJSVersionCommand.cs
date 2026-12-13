using Spectre.Console;
using Spectre.Console.Cli;
using System.Collections.Generic;
using System.ComponentModel;
using WebDev.Tool.Helper.NodeJs;
using WebDev.Tool.Helper.Internal;

namespace WebDev.Tool.Commands.ModeJS
{
    internal class NodeJSVersionCommand(IDebugOutputHelper _debugOutputHelper, INodeJsVersionHelper _nodeJsVersionHelper) : Command<NodeJSVersionCommand.Settings>
    {
        private Settings settings;

        public class Settings : LogCommandSettings
        {
            [CommandArgument(0, "[Version]")]
            [Description("Set this parameter to change the active nodejs version (e.g. 22, 22.14.0, lts/*). Leave this parameter empty to show the current version.")]
            public string Version { get; set; }
        }

        public override int Execute(CommandContext context, Settings settings)
        {
            _debugOutputHelper.WriteInfoOutput("Executing NodeJSVersionCommand", this);

            this.settings = settings;

            if (this.settings.Version != null)
            {
                _nodeJsVersionHelper.SetNewNodeJSVersion(this.settings.Version);

                return 0;
            }

            try
            {
                string result = _nodeJsVersionHelper.GetCurrentNodeJSVersion();
                AnsiConsole.WriteLine(result);
            }
            catch
            {
                AnsiConsole.MarkupLine("[yellow]No active NodeJS version found.[/]");
            }

            if (!AnsiConsole.Confirm("Do you want to change the active nodejs version?", false))
            {
                return 0;
            }

            List<NodeJsVersionChoice> availableNodeJSVersions = [];
            AnsiConsole.Status()
                .Start("Loading available NodeJS versions...", _ =>
                {
                    availableNodeJSVersions = _nodeJsVersionHelper.GetSelectableNodeJSVersions();
                });

            availableNodeJSVersions.Add(new NodeJsVersionChoice(
                Version: string.Empty,
                Label: "Custom version...",
                IsCustom: true
            ));

            var selectedChoice = AnsiConsole.Prompt(
                new SelectionPrompt<NodeJsVersionChoice>()
                    .Title("Select the new active NodeJS version")
                    .PageSize(12)
                    .EnableSearch()
                    .UseConverter(choice => Markup.Escape(choice.Label))
                    .AddChoices(availableNodeJSVersions)
            );

            var newVersion = selectedChoice.IsCustom
                ? AnsiConsole.Ask<string>("Enter the NodeJS version (e.g. [green]22[/], [green]20.19.0[/], [green]lts/*[/]):")
                : selectedChoice.Version;

            _nodeJsVersionHelper.SetNewNodeJSVersion(newVersion);

            return 0;
        }
    }
}
