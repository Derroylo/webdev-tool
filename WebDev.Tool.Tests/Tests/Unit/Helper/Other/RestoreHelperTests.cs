using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Helper.NodeJs;
using WebDev.Tool.Helper.Php;

namespace WebDev.Tool.Tests.Tests.Unit.Helper.Other;

[Trait("Category", "Unit")]
public class RestoreHelperTests
{
    private static (RestoreHelper Helper, IPhpHelper Php, IPhpIniHelper PhpIni, INodeJsVersionHelper NodeJs, Configuration Config) CreateSut()
    {
        var php = Substitute.For<IPhpHelper>();
        var phpIni = Substitute.For<IPhpIniHelper>();
        var nodeJs = Substitute.For<INodeJsVersionHelper>();
        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var config = new Configuration();
        var state = new ConfigState { AppConfig = config };

        var helper = new RestoreHelper(
            php, phpIni, nodeJs,
            new PhpConfig(path, env, state),
            new NodeJsConfig(path, env, state));

        return (helper, php, phpIni, nodeJs, config);
    }

    [Fact]
    public void RestorePhpVersion_Should_Skip_When_Empty_And_Set_When_Configured()
    {
        var (helper, php, _, _, config) = CreateSut();

        config.Php.Version = "";
        helper.RestorePhpVersion();
        php.DidNotReceive().SetNewPhpVersion(Arg.Any<string>());

        config.Php.Version = "8.3";
        helper.RestorePhpVersion();
        php.Received(1).SetNewPhpVersion("8.3");
    }

    [Fact]
    public void RestorePhpIni_Should_Skip_When_No_Settings_And_Update_When_Configured()
    {
        var (helper, _, phpIni, _, config) = CreateSut();

        helper.RestorePhpIni();
        phpIni.DidNotReceive().UpdatePhpIniFiles();

        config.Php.Config["memory_limit"] = "512M";
        helper.RestorePhpIni();
        phpIni.Received(1).UpdatePhpIniFiles();
    }

    [Fact]
    public void RestoreNodeJsVersion_Should_Skip_When_Empty_And_Set_When_Configured()
    {
        var (helper, _, _, nodeJs, config) = CreateSut();

        config.Nodejs.Version = "";
        helper.RestoreNodeJsVersion();
        nodeJs.DidNotReceive().SetNewNodeJSVersion(Arg.Any<string>());

        config.Nodejs.Version = "22.11.0";
        helper.RestoreNodeJsVersion();
        nodeJs.Received(1).SetNewNodeJSVersion("22.11.0");
    }
}
