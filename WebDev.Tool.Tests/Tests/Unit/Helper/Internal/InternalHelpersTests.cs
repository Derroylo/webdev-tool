using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Tests.Helpers;

namespace WebDev.Tool.Tests.Tests.Unit.Helper.Internal;

[Trait("Category", "Unit")]
public class InternalHelpersTests
{
    [Fact]
    public void EnvironmentHelper_DisableProgramHeader_Should_Disable_Header()
    {
        var prev = Environment.GetEnvironmentVariable("WEBDEV_DISABLE_HEADER");
        try
        {
            Environment.SetEnvironmentVariable("WEBDEV_DISABLE_HEADER", null);
            var helper = new EnvironmentHelper();

            helper.IsProgramHeaderDisabled().Should().BeFalse();
            helper.DisableProgramHeader();
            helper.IsProgramHeaderDisabled().Should().BeTrue();
        }
        finally
        {
            Environment.SetEnvironmentVariable("WEBDEV_DISABLE_HEADER", prev);
        }
    }

    [Fact]
    public void PathHelper_GetWorkspacePath_Host_Should_Return_CurrentDirectory()
    {
        var helper = new PathHelper();
        helper.GetWorkspacePath(insideContainer: false).Should().Be(Directory.GetCurrentDirectory());
    }

    [Fact]
    public void PathHelper_GetRootDirectory_Should_Respect_EnvVar()
    {
        var prev = Environment.GetEnvironmentVariable("WEBDEV_ROOT_DIR");
        try
        {
            Environment.SetEnvironmentVariable("WEBDEV_ROOT_DIR", "/custom/webdev/root");
            var helper = new PathHelper();
            helper.GetRootDirectory().Should().Be("/custom/webdev/root");
        }
        finally
        {
            Environment.SetEnvironmentVariable("WEBDEV_ROOT_DIR", prev);
        }
    }

    [Fact]
    public void ConfigWriter_And_ConfigReader_Should_RoundTrip_Configuration()
    {
        using var temp = new TempDirectory();
        var file = Path.Combine(temp.Path, "webdev.yml");

        var original = new Configuration();
        original.Php.Version = "8.3";
        original.Nodejs.Version = "22.11.0";
        original.Config.WorkspaceFolder = "sub-workspaces";

        ConfigWriter.WriteConfigFile(file, original);
        File.Exists(file).Should().BeTrue();

        var loaded = ConfigReader.ReadConfigFile(file);
        loaded.Php.Version.Should().Be("8.3");
        loaded.Nodejs.Version.Should().Be("22.11.0");
        loaded.Config.WorkspaceFolder.Should().Be("sub-workspaces");
    }

    [Fact]
    public void DebugOutputHelper_Should_Not_Throw_When_Logging_Messages()
    {
        var helper = new DebugOutputHelper();
        var act = () =>
        {
            helper.WriteInfoOutput("info", this);
            helper.WriteWarningOutput("warn", this);
            helper.WriteErrorOutput("err", this);
        };
        act.Should().NotThrow();
    }
}
