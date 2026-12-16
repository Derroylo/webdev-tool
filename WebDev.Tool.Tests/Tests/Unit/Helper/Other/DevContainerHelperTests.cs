using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.DevContainer;
using WebDev.Tool.Tests.Helpers;

namespace WebDev.Tool.Tests.Tests.Unit.Helper.Other;

[Trait("Category", "Unit")]
public class DevContainerHelperTests
{
    [Fact]
    public void ReadDevContainerConfig_Should_Strip_SingleLine_And_MultiLine_Comments()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".devcontainer/devcontainer.json",
            """
            {
              // Single line comment
              "name": "TestContainer",
              /* Multi-line
                 comment */
              "service": "web"
            }
            """);

        var helper = new DevContainerHelper(Substitute.For<IExecCommand>());
        using var doc = helper.ReadDevContainerConfig(temp.Path);

        doc.RootElement.GetProperty("name").GetString().Should().Be("TestContainer");
        doc.RootElement.GetProperty("service").GetString().Should().Be("web");
    }

    [Fact]
    public void GetDevContainerId_Should_Return_ContainerId_From_Docker_Ps()
    {
        var exec = Substitute.For<IExecCommand>();
        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker ps --filter"))).Returns("container-abc\n");

        var helper = new DevContainerHelper(exec);
        helper.GetDevContainerId().Should().Be("container-abc");
    }

    [Fact]
    public void GetDevContainerId_Should_Return_Null_When_No_Container_Running()
    {
        var exec = Substitute.For<IExecCommand>();
        exec.Exec(Arg.Any<string>()).Returns("");

        var helper = new DevContainerHelper(exec);
        helper.GetDevContainerId().Should().BeNull();
    }

    [Fact]
    public void GetDevContainerId_Should_Fallback_To_Any_DevContainer_Label_When_Workspace_Specific_Empty()
    {
        var exec = Substitute.For<IExecCommand>();
        exec.Exec(Arg.Is<string>(s => s.Contains("devcontainer.local_folder="))).Returns("");
        exec.Exec("docker ps --filter \"label=devcontainer.local_folder\" --format \"{{.ID}}\"").Returns("fallback-id\n");

        var helper = new DevContainerHelper(exec);
        helper.GetDevContainerId().Should().Be("fallback-id");
    }
}
