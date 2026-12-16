using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Helper.NodeJs;

namespace WebDev.Tool.Tests.Tests.Unit;

[Trait("Category", "Unit")]
[Collection("AnsiConsole")]
public class NodeJsVersionTests
{
    private static (NodeJsVersionHelper Helper, INodeJsPackageHelper PkgHelper, NodeJsConfig Config, IExecCommand Exec) CreateSut()
    {
        var pkgHelper = Substitute.For<INodeJsPackageHelper>();
        var exec = Substitute.For<IExecCommand>();
        var state = new ConfigState { AppConfig = new Configuration() };
        var config = new NodeJsConfig(Substitute.For<IPathHelper>(), Substitute.For<IEnvironmentHelper>(), state);
        var helper = new NodeJsVersionHelper(pkgHelper, config, exec);
        return (helper, pkgHelper, config, exec);
    }

    [Fact]
    public void GetCurrentNodeJSVersion_Should_Parse_Direct_Node_Output()
    {
        var (helper, _, _, exec) = CreateSut();
        exec.ExecWithExitCode("node -v").Returns((0, "v22.11.0"));

        helper.GetCurrentNodeJSVersion().Should().Be("22.11.0");
    }

    [Fact]
    public void GetCurrentNodeJSVersion_Should_Fallback_To_Nvm_When_Direct_Node_Fails()
    {
        var (helper, _, _, exec) = CreateSut();
        exec.ExecWithExitCode("node -v").Returns((127, "bash: node: command not found"));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("nvm.sh") && s.Contains("node -v")))
            .Returns((0, "v20.18.1"));

        helper.GetCurrentNodeJSVersion().Should().Be("20.18.1");
    }

    [Fact]
    public void GetCurrentNodeJSVersion_Should_Throw_When_Both_Direct_And_Nvm_Fail()
    {
        var (helper, _, _, exec) = CreateSut();
        exec.ExecWithExitCode("node -v").Returns((127, "command not found"));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("nvm.sh")))
            .Returns((127, "nvm.sh not found"));

        var act = () => helper.GetCurrentNodeJSVersion();
        act.Should().Throw<Exception>().WithMessage("*Failed to parse the node version*");
    }

    [Fact]
    public void SetNewNodeJSVersion_Should_Do_Nothing_When_Already_On_Target_Version()
    {
        var (helper, _, config, exec) = CreateSut();
        exec.ExecWithExitCode("node -v").Returns((0, "v22.11.0"));

        helper.SetNewNodeJSVersion("22.11.0");

        exec.DidNotReceive().ExecWithExitCode(Arg.Is<string>(s => s.Contains("nvm install")), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>());
        config.ConfigUpdated.Should().BeFalse();
    }

    [Fact]
    public void SetNewNodeJSVersion_Should_Install_Write_Marker_And_Update_Config()
    {
        var markerFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".nodejs");
        if (File.Exists(markerFile)) File.Delete(markerFile);

        try
        {
            var (helper, pkgHelper, config, exec) = CreateSut();
            exec.ExecWithExitCode("node -v").Returns((0, "v20.18.1"));
            exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("npm list -g")), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>())
                .Returns((0, "{}"));
            pkgHelper.GetCurrentInstalledNodeJSPackages("{}").Returns([]);
            exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("nvm install 22.11.0 && nvm alias default 22.11.0")), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>())
                .Returns((0, "Now using node v22.11.0"));

            helper.SetNewNodeJSVersion("v22.11.0");

            File.Exists(markerFile).Should().BeTrue();
            File.ReadAllText(markerFile).Should().Be("22.11.0");
            config.NodeJsVersion.Should().Be("22.11.0");
            config.ConfigUpdated.Should().BeTrue();
        }
        finally
        {
            if (File.Exists(markerFile)) File.Delete(markerFile);
        }
    }

    [Fact]
    public void SetNewNodeJSVersion_Should_Not_Write_Marker_Or_Update_Config_When_Install_Fails()
    {
        var markerFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".nodejs");
        if (File.Exists(markerFile)) File.Delete(markerFile);

        var (helper, pkgHelper, config, exec) = CreateSut();
        exec.ExecWithExitCode("node -v").Returns((0, "v20.18.1"));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("npm list -g")), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>())
            .Returns((0, "{}"));
        pkgHelper.GetCurrentInstalledNodeJSPackages("{}").Returns([]);
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("nvm install 99.0.0")), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>())
            .Returns((1, "Version '99.0.0' not found"));

        helper.SetNewNodeJSVersion("99.0.0");

        File.Exists(markerFile).Should().BeFalse();
        config.ConfigUpdated.Should().BeFalse();
    }

    [Fact]
    public void SetNewNodeJSVersion_Should_Resolve_Partial_Version_And_Reinstall_Global_Packages()
    {
        var markerFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".nodejs");
        if (File.Exists(markerFile)) File.Delete(markerFile);

        try
        {
            var (helper, pkgHelper, config, exec) = CreateSut();
            exec.ExecWithExitCode("node -v").Returns((0, "v20.18.1"));
            exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("nvm version-remote 22")), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>())
                .Returns((0, "v22.12.0"));
            exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("npm list -g")), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>())
                .Returns((0, "{\"dependencies\":{\"typescript\":{}}}"));
            pkgHelper.GetCurrentInstalledNodeJSPackages(Arg.Any<string>()).Returns(["typescript", "yarn"], []);
            exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("nvm install 22.12.0")), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>())
                .Returns((0, "Now using node v22.12.0"));
            exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("npm install -g")), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>())
                .Returns((0, "added 2 packages"));

            helper.SetNewNodeJSVersion("22");

            config.NodeJsVersion.Should().Be("22.12.0");
            File.ReadAllText(markerFile).Should().Be("22.12.0");
            pkgHelper.Received(2).GetCurrentInstalledNodeJSPackages(Arg.Any<string>());
        }
        finally
        {
            if (File.Exists(markerFile)) File.Delete(markerFile);
        }
    }
}
