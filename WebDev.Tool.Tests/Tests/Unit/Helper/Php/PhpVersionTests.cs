using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Helper.Php;

namespace WebDev.Tool.Tests.Tests.Unit;

[Trait("Category", "Unit")]
[Collection("AnsiConsole")]
public class PhpVersionTests
{
    [Fact]
    public void GetAvailablePhpVersions_Should_Parse_Deduplicate_And_Sort_Descending()
    {
        var exec = Substitute.For<IExecCommand>();
        exec.Exec("update-alternatives --query php").Returns(
            """
            Name: php
            Link: /usr/bin/php
            Alternative: /usr/bin/php8.1
            Priority: 81
            Alternative: /usr/bin/php8.3
            Priority: 83
            Alternative: /usr/bin/php8.2
            Priority: 82
            Alternative: /usr/bin/php8.3
            """);

        var helper = new PhpVersionHelper(exec);
        var versions = helper.GetAvailablePhpVersions();

        versions.Should().Equal("8.3", "8.2", "8.1");
    }

    [Fact]
    public void GetAvailablePhpVersions_Should_Return_Empty_When_Output_Has_No_Matches()
    {
        var exec = Substitute.For<IExecCommand>();
        exec.Exec("update-alternatives --query php").Returns("update-alternatives: error: no alternatives for php");

        var helper = new PhpVersionHelper(exec);
        helper.GetAvailablePhpVersions().Should().BeEmpty();
    }

    [Theory]
    [InlineData("PHP 8.2.15 (cli) (built: Jan 19 2024 14:22:01) (NTS)", "8.2")]
    [InlineData("PHP 8.3.0 (cli)", "8.3")]
    [InlineData("PHP 7.4.33 (cli)", "7.4")]
    public void GetCurrentPhpVersion_Should_Parse_MajorMinor_Version(string output, string expected)
    {
        var exec = Substitute.For<IExecCommand>();
        exec.Exec("php -version").Returns(output);

        var helper = new PhpVersionHelper(exec);
        helper.GetCurrentPhpVersion().Should().Be(expected);
    }

    [Fact]
    public void GetCurrentPhpVersion_Should_Throw_When_Output_Is_Invalid()
    {
        var exec = Substitute.For<IExecCommand>();
        exec.Exec("php -version").Returns("bash: php: command not found");

        var helper = new PhpVersionHelper(exec);
        var act = () => helper.GetCurrentPhpVersion();

        act.Should().Throw<Exception>().WithMessage("*Failed to parse the php version*");
    }

    [Fact]
    public void SetNewPhpVersion_Should_Abort_When_Version_Is_Not_Available()
    {
        var versionHelper = Substitute.For<IPhpVersionHelper>();
        var debug = Substitute.For<IDebugOutputHelper>();
        var exec = Substitute.For<IExecCommand>();
        var state = new ConfigState { AppConfig = new Configuration() };
        var phpConfig = new PhpConfig(Substitute.For<IPathHelper>(), Substitute.For<IEnvironmentHelper>(), state);

        versionHelper.GetAvailablePhpVersions().Returns(["8.3", "8.2"]);

        var helper = new PhpHelper(versionHelper, debug, phpConfig, exec);
        helper.SetNewPhpVersion("7.4");

        exec.DidNotReceive().Exec(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>());
        phpConfig.ConfigUpdated.Should().BeFalse();
    }

    [Fact]
    public void SetNewPhpVersion_Should_Switch_Alternatives_Apache_And_Update_Config()
    {
        var versionHelper = Substitute.For<IPhpVersionHelper>();
        var debug = Substitute.For<IDebugOutputHelper>();
        var exec = Substitute.For<IExecCommand>();
        var state = new ConfigState { AppConfig = new Configuration() };
        state.AppConfig.Php.Version = "8.2";
        var phpConfig = new PhpConfig(Substitute.For<IPathHelper>(), Substitute.For<IEnvironmentHelper>(), state);

        versionHelper.GetAvailablePhpVersions().Returns(["8.3", "8.2"]);
        versionHelper.GetCurrentPhpVersion().Returns("8.2");
        versionHelper.GetCurrentPhpVersionOutput().Returns("PHP 8.3.4 (cli)");
        exec.Exec("apt list --installed").Returns("php8.3-cli/jammy,now 8.3.4");

        var helper = new PhpHelper(versionHelper, debug, phpConfig, exec);
        helper.SetNewPhpVersion("8.3");

        exec.Received(1).Exec("sudo update-alternatives --set php /usr/bin/php8.3");
        exec.Received(1).Exec("sudo update-alternatives --set php-config /usr/bin/php-config8.3");
        exec.Received(1).Exec("sudo update-alternatives --set phpize /usr/bin/phpize8.3");
        exec.Received(1).Exec("sudo apt-get update");
        exec.Received(1).Exec("sudo apt-get install -y libapache2-mod-php8.3");
        exec.Received(1).Exec("sudo a2dismod php8.2");
        exec.Received(1).Exec("sudo a2enmod php8.3");
        exec.Received(1).Exec("apachectl stop");
        exec.Received(1).Exec("apachectl start");
        phpConfig.PhpVersion.Should().Be("8.3");
        phpConfig.ConfigUpdated.Should().BeTrue();
    }

    [Fact]
    public void SetNewPhpVersion_Should_Not_Update_Config_When_Validation_Fails()
    {
        var versionHelper = Substitute.For<IPhpVersionHelper>();
        var debug = Substitute.For<IDebugOutputHelper>();
        var exec = Substitute.For<IExecCommand>();
        var state = new ConfigState { AppConfig = new Configuration() };
        state.AppConfig.Php.Version = "8.2";
        var phpConfig = new PhpConfig(Substitute.For<IPathHelper>(), Substitute.For<IEnvironmentHelper>(), state);

        versionHelper.GetAvailablePhpVersions().Returns(["8.3", "8.2"]);
        versionHelper.GetCurrentPhpVersion().Returns("8.2");
        versionHelper.GetCurrentPhpVersionOutput().Returns("PHP 8.2.15 (cli)"); // Still 8.2

        var helper = new PhpHelper(versionHelper, debug, phpConfig, exec);
        helper.SetNewPhpVersion("8.3");

        exec.Received(1).Exec("apachectl stop");
        exec.Received(1).Exec("apachectl start");
        phpConfig.ConfigUpdated.Should().BeFalse();
    }
}
