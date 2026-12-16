using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Helper.Php;

namespace WebDev.Tool.Tests.Tests.Unit.Helper.Php;

[Trait("Category", "Unit")]
public class PhpIniAndPackagesHelperTests
{
    [Fact]
    public void PhpIniHelper_GetPhpIniPath_Should_Delegate_To_ExecCommand()
    {
        var versionHelper = Substitute.For<IPhpVersionHelper>();
        var exec = Substitute.For<IExecCommand>();
        exec.Exec("php -i | grep 'Configuration File'").Returns("Configuration File (php.ini) Path => /etc/php/8.3/cli");

        var state = new ConfigState { AppConfig = new Configuration() };
        var phpConfig = new PhpConfig(Substitute.For<IPathHelper>(), Substitute.For<IEnvironmentHelper>(), state);
        var helper = new PhpIniHelper(versionHelper, phpConfig, Substitute.For<IDebugOutputHelper>(), exec);

        helper.GetPhpIniPath().Should().Contain("/etc/php/8.3/cli");
    }

    [Fact]
    public void PhpIniHelper_UpdatePhpIniFiles_Should_Do_Nothing_When_No_Custom_Settings()
    {
        var versionHelper = Substitute.For<IPhpVersionHelper>();
        versionHelper.GetCurrentPhpVersion().Returns("8.3");
        var exec = Substitute.For<IExecCommand>();

        var state = new ConfigState { AppConfig = new Configuration() };
        var phpConfig = new PhpConfig(Substitute.For<IPathHelper>(), Substitute.For<IEnvironmentHelper>(), state);
        var helper = new PhpIniHelper(versionHelper, phpConfig, Substitute.For<IDebugOutputHelper>(), exec);

        helper.UpdatePhpIniFiles();

        exec.DidNotReceive().Exec(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>());
    }

    [Fact]
    public void PhpIniHelper_AddSettingToPhpIni_Should_Ignore_Invalid_Input_And_Generate_Web_And_Cli_Ini_Files()
    {
        var versionHelper = Substitute.For<IPhpVersionHelper>();
        versionHelper.GetCurrentPhpVersion().Returns("8.3");
        var exec = Substitute.For<IExecCommand>();

        var state = new ConfigState { AppConfig = new Configuration() };
        var phpConfig = new PhpConfig(Substitute.For<IPathHelper>(), Substitute.For<IEnvironmentHelper>(), state);
        var helper = new PhpIniHelper(versionHelper, phpConfig, Substitute.For<IDebugOutputHelper>(), exec);

        // Invalid input (name <= 3 chars or empty value)
        helper.AddSettingToPhpIni("abc", "1");
        helper.AddSettingToPhpIni("memory_limit", "");
        phpConfig.ConfigUpdated.Should().BeFalse();

        // Global, web-override, and cli-specific settings
        helper.AddSettingToPhpIni("memory_limit", "256M");
        helper.AddSettingToPhpIni("memory_limit", "512M", setForWeb: true);
        helper.AddSettingToPhpIni("max_execution_time", "0", setForCLI: true);

        phpConfig.Config["memory_limit"].Should().Be("256M");
        phpConfig.ConfigWeb["memory_limit"].Should().Be("512M");
        phpConfig.ConfigCli["max_execution_time"].Should().Be("0");
        phpConfig.ConfigUpdated.Should().BeTrue();

        exec.Received().Exec(Arg.Is<string>(s => s.Contains("/etc/php/8.3/cli/conf.d/custom.ini")));
        exec.Received().Exec(Arg.Is<string>(s => s.Contains("/etc/php/8.3/apache2/conf.d/custom.ini")));
        exec.Received().Exec("apachectl stop");
        exec.Received().Exec("apachectl start");
    }

    [Fact]
    public void PhpPackagesHelper_InstallPackages_Should_Rewrite_Php_Prefix_Restart_Apache_And_Save_Config()
    {
        var debug = Substitute.For<IDebugOutputHelper>();
        var configHelper = Substitute.For<IConfigHelper>();
        var exec = Substitute.For<IExecCommand>();
        var state = new ConfigState { AppConfig = new Configuration() };
        var phpConfig = new PhpConfig(Substitute.For<IPathHelper>(), Substitute.For<IEnvironmentHelper>(), state);

        var helper = new PhpPackagesHelper(debug, configHelper, exec, phpConfig);
        helper.InstallPackages(["php-gd", "php-intl"], "8.3");

        exec.Received(1).Exec("sudo pecl channel-update pecl.php.net");
        exec.Received(1).Exec("sudo apt-get update");
        exec.Received(1).Exec("sudo apt-get install -y php8.3-gd php8.3-intl");
        exec.Received(1).Exec("apachectl stop");
        exec.Received(1).Exec("apachectl start");
        phpConfig.Packages.Should().BeEquivalentTo(["php-gd", "php-intl"]);
        configHelper.ConfigUpdated.Should().BeTrue();
    }

    [Fact]
    public void PhpPackagesHelper_InstallPackages_Should_Not_Duplicate_Existing_Packages()
    {
        var debug = Substitute.For<IDebugOutputHelper>();
        var configHelper = Substitute.For<IConfigHelper>();
        var exec = Substitute.For<IExecCommand>();
        var config = new Configuration();
        config.Php.Packages.Add("php-gd");
        var state = new ConfigState { AppConfig = config };
        var phpConfig = new PhpConfig(Substitute.For<IPathHelper>(), Substitute.For<IEnvironmentHelper>(), state);

        var helper = new PhpPackagesHelper(debug, configHelper, exec, phpConfig);
        helper.InstallPackages(["php-gd"], "8.3");

        phpConfig.Packages.Should().HaveCount(1);
    }
}
