using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Helper.Migration;
using WebDev.Tool.Helper.Mysql;
using WebDev.Tool.Tests.Helpers;

namespace WebDev.Tool.Tests.Tests.Unit;

[Trait("Category", "Unit")]
public class ConfigAndMigrationTests
{
    [Fact]
    public void ConfigHelper_Should_Initialize_Default_Main_Workspace_When_ConfigFile_Missing()
    {
        using var temp = new TempDirectory();
        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        env.IsRunningInDevContainer().Returns(false);
        path.GetWorkspacePath(false).Returns(temp.Path);

        var state = new ConfigState();
        var configHelper = new ConfigHelper(path, env, state);
        var workspaces = new WorkspacesConfig(path, env, state);

        configHelper.ReadConfigFile();

        configHelper.ConfigFileExists.Should().BeFalse();
        configHelper.IsConfigFileValid.Should().BeFalse();
        configHelper.IsConfigFileLoaded.Should().BeFalse();
        workspaces.Workspaces.Should().ContainKey("main");
    }

    [Fact]
    public void ConfigHelper_Should_Load_Valid_Yaml_And_Ensure_Main_Workspace_Exists()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".devcontainer/webdev.yml",
            """
            php:
              version: "8.3"
            nodejs:
              version: "22.11.0"
            """);

        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        env.IsRunningInDevContainer().Returns(true);
        path.GetWorkspacePath(true).Returns(temp.Path);

        var state = new ConfigState();
        var configHelper = new ConfigHelper(path, env, state);
        var phpConfig = new PhpConfig(path, env, state);
        var nodeConfig = new NodeJsConfig(path, env, state);
        var workspaces = new WorkspacesConfig(path, env, state);

        configHelper.ReadConfigFile();

        configHelper.ConfigFileExists.Should().BeTrue();
        configHelper.IsConfigFileValid.Should().BeTrue();
        configHelper.IsConfigFileLoaded.Should().BeTrue();
        phpConfig.PhpVersion.Should().Be("8.3");
        nodeConfig.NodeJsVersion.Should().Be("22.11.0");
        workspaces.Workspaces.Should().ContainKey("main");
    }

    [Fact]
    public void ConfigHelper_Should_Handle_Invalid_Yaml_With_And_Without_Rethrow()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".devcontainer/webdev.yml", "php:\n  version: [unclosed");

        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        env.IsRunningInDevContainer().Returns(false);
        path.GetWorkspacePath(false).Returns(temp.Path);

        var state = new ConfigState();
        var configHelper = new ConfigHelper(path, env, state);

        // Without rethrow
        configHelper.ReadConfigFile(rethrowParseException: false);
        configHelper.ConfigFileExists.Should().BeTrue();
        configHelper.IsConfigFileValid.Should().BeFalse();
        configHelper.IsConfigFileLoaded.Should().BeFalse();

        // With rethrow
        var act = () => configHelper.ReadConfigFile(rethrowParseException: true);
        act.Should().Throw<Exception>();
        configHelper.IsConfigFileValid.Should().BeFalse();
    }

    [Fact]
    public void ConfigHelper_Should_Isolate_State_Between_Instances()
    {
        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();

        var state1 = new ConfigState { AppConfig = new Configuration() };
        var state2 = new ConfigState { AppConfig = new Configuration() };

        var php1 = new PhpConfig(path, env, state1);
        var php2 = new PhpConfig(path, env, state2);

        php1.PhpVersion = "8.3";
        php2.PhpVersion = "8.1";

        php1.PhpVersion.Should().Be("8.3");
        php2.PhpVersion.Should().Be("8.1");
    }

    [Fact]
    public void MigrationHelper_HasPendingMigrations_Should_Return_False_For_Clean_Workspace()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".devcontainer/webdev.yml", "php:\n  version: \"8.3\"\n");

        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var debug = Substitute.For<IDebugOutputHelper>();
        var mysql = Substitute.For<IMysqlHelper>();

        env.IsRunningInDevContainer().Returns(false);
        path.GetWorkspacePath(false).Returns(temp.Path);

        var state = new ConfigState();
        var configHelper = new ConfigHelper(path, env, state);
        configHelper.ReadConfigFile();

        var generalConfig = new GeneralConfig(path, env, state);
        var workspacesConfig = new WorkspacesConfig(path, env, state);

        var migrationHelper = new MigrationHelper(path, env, generalConfig, workspacesConfig, debug, mysql, Substitute.For<IExecCommand>());

        migrationHelper.HasPendingMigrations().Should().BeFalse();
    }

    [Fact]
    public void MigrationHelper_HasPendingMigrations_Should_Detect_Deprecated_AllowPreReleases_Setting()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".devcontainer/webdev.yml", "allowPreReleases: true\n");

        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var debug = Substitute.For<IDebugOutputHelper>();
        var mysql = Substitute.For<IMysqlHelper>();

        env.IsRunningInDevContainer().Returns(false);
        path.GetWorkspacePath(false).Returns(temp.Path);

        var state = new ConfigState();
        var configHelper = new ConfigHelper(path, env, state);
        configHelper.ReadConfigFile();

        var generalConfig = new GeneralConfig(path, env, state);
        var workspacesConfig = new WorkspacesConfig(path, env, state);

        var migrationHelper = new MigrationHelper(path, env, generalConfig, workspacesConfig, debug, mysql, Substitute.For<IExecCommand>());

        migrationHelper.HasPendingMigrations().Should().BeTrue();
    }
}
