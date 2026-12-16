using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Classes;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Tests.Helpers;

namespace WebDev.Tool.Tests.Tests.Unit;

[Trait("Category", "Unit")]
public class CustomCommandsAndTranslationTests
{
    [Fact]
    public void CustomCommandsLoader_Should_Parse_Command_Branch_Description_Env_And_Arguments()
    {
        using var temp = new TempDirectory();
        var scriptsDir = temp.CreateSubDirectory("custom-scripts");
        temp.WriteFile("custom-scripts/deploy.sh",
            """
            #!/usr/bin/env bash
            # webDevBranch: ops
            # webDevBranchDescription: Operations commands
            # webDevCommand: deploy
            # webDevDescription: Deploy the application
            # webDevEnv: devcontainer
            # webDevArgument: target
            echo "deploying $1"
            """);

        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        env.IsRunningInDevContainer().Returns(true);
        path.GetWorkspacePath(true).Returns(temp.Path);

        var config = new Configuration();
        config.ShellScripts.AdditionalDirectories.Add(scriptsDir);
        var state = new ConfigState { AppConfig = config };

        var loader = new CustomCommandsLoader(
            new ShellScriptConfig(path, env, state),
            new WorkspacesConfig(path, env, state),
            new GeneralConfig(path, env, state),
            path, env);

        var branches = loader.Load();

        branches.Should().ContainKey("ops");
        branches["ops"].Description.Should().Be("Operations commands");
        branches["ops"].Commands.Should().ContainSingle(c => c.Command == "deploy");

        var cmd = branches["ops"].Commands.Single(c => c.Command == "deploy");
        cmd.Description.Should().Be("Deploy the application");
        cmd.Env.Should().Be("devcontainer");
        cmd.Arguments.Should().Contain("target");
    }

    [Fact]
    public void TranslationHelper_Should_Load_Workspace_Translations_And_Fallback_To_Key()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".webdev/translations/en.yml",
            """
            greeting: "Hello {0}"
            simple_key: "Simple Value"
            """);

        var appSettings = Substitute.For<IAppSettingsHelper>();
        appSettings.AppSettings.Returns(new WebDev.Tool.Classes.Settings.AppSettings { Language = "en" });

        var path = Substitute.For<IPathHelper>();
        path.GetWorkspacePath(false).Returns(temp.Path);

        var helper = new TranslationHelper(appSettings, path);

        helper.GetString("simple_key").Should().Be("Simple Value");
        helper.GetString("greeting", "World").Should().Be("Hello World");
        helper.GetString("non_existent_key").Should().Be("non_existent_key");
    }
}
