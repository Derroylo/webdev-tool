using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.NodeJs;
using WebDev.Tool.Helper.Php;

namespace WebDev.Tool.Tests.Tests.Unit;

[Trait("Category", "Unit")]
[Collection("AnsiConsole")]
public class NodeJsPackageAndPhpHelpersTests
{
    [Fact]
    public void NodeJsPackageHelper_Should_Parse_Json_And_Exclude_Npm_And_Corepack()
    {
        var exec = Substitute.For<IExecCommand>();
        var helper = new NodeJsPackageHelper(exec);

        var json = """
        {
          "dependencies": {
            "npm": { "version": "10.8.2" },
            "corepack": { "version": "0.29.0" },
            "@angular/cli": { "version": "18.0.0" },
            "typescript": { "version": "5.6.0" }
          }
        }
        """;

        var packages = helper.GetCurrentInstalledNodeJSPackages(json);

        packages.Should().BeEquivalentTo(["@angular/cli", "typescript"]);
    }

    [Fact]
    public void NodeJsPackageHelper_Should_Fallback_To_Regex_When_Output_Is_Plain_Text()
    {
        var exec = Substitute.For<IExecCommand>();
        var helper = new NodeJsPackageHelper(exec);

        var text = """
        /usr/local/lib
        ├── npm@10.8.2
        ├── corepack@0.29.0
        ├── yarn@1.22.22
        └── @vue/cli@5.0.8
        """;

        var packages = helper.GetCurrentInstalledNodeJSPackages(text);

        packages.Should().BeEquivalentTo(["yarn", "@vue/cli"]);
    }

    [Fact]
    public void NodeJsPackageHelper_Should_Return_Empty_For_Blank_Output()
    {
        var exec = Substitute.For<IExecCommand>();
        var helper = new NodeJsPackageHelper(exec);

        helper.GetCurrentInstalledNodeJSPackages("   ").Should().BeEmpty();
    }

    [Fact]
    public void PhpDebugHelper_GetCurrentSettings_Should_Detect_Inactive_Cli_Xdebug()
    {
        var exec = Substitute.For<IExecCommand>();
        exec.Exec("php -r 'xdebug_info();'").Returns("Fatal error: Uncaught Error: Call to undefined function xdebug_info()");

        var helper = new PhpDebugHelper(exec);
        var settings = helper.GetCurrentSettings();

        settings["cli"].Should().Be("Not installed/inactive");
    }
}
