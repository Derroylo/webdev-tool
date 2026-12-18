using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.DevContainer;
using WebDev.Tool.Helper.Docker;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Tests.Helpers;

namespace WebDev.Tool.Tests.Tests.Unit;

[Trait("Category", "Unit")]
public class DockerHelperTests
{
    [Fact]
    public void GetRunningContainers_Should_Split_Lines_And_Handle_Empty()
    {
        var exec = Substitute.For<IExecCommand>();
        var compose = Substitute.For<IDockerComposeHelper>();
        var devContainer = Substitute.For<IDevContainerHelper>();
        var helper = new DockerHelper(exec, compose, devContainer);

        exec.Exec("docker ps -q -f status=running -f name=web").Returns("id1\nid2");
        helper.GetRunningContainers("web").Should().Equal("id1", "id2");

        exec.Exec("docker ps -q -f status=running -f name=none").Returns("   ");
        helper.GetRunningContainers("none").Should().BeEmpty();
    }

    [Fact]
    public void GetRunningDevContainers_Should_Include_DevContainer_Project_Siblings_And_DotDevcontainer_WorkDirs()
    {
        var exec = Substitute.For<IExecCommand>();
        var compose = Substitute.For<IDockerComposeHelper>();
        var devContainer = Substitute.For<IDevContainerHelper>();
        var helper = new DockerHelper(exec, compose, devContainer);

        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker ps -f status=running --format '")))
            .Returns(string.Join("\n",
                "c1|/workspace/proj1|proj1|/workspace/proj1/.devcontainer",
                "c2||proj1|/workspace/proj1/.devcontainer",
                "c3||proj2|/workspace/proj2/.devcontainer",
                "c4||other|/opt/other"));

        var result = helper.GetRunningDevContainers();
        result.Should().BeEquivalentTo(["c1", "c2", "c3"]);
    }

    [Fact]
    public void StopContainer_Should_Call_ExecWithDirectOutput()
    {
        var exec = Substitute.For<IExecCommand>();
        var helper = new DockerHelper(exec, Substitute.For<IDockerComposeHelper>(), Substitute.For<IDevContainerHelper>());

        helper.StopContainer("my-container");

        exec.Received(1).ExecWithDirectOutput("docker stop my-container");
    }

    [Fact]
    public void GetRunningServiceContainerId_Should_Return_Null_For_Empty_ServiceName()
    {
        var helper = new DockerHelper(Substitute.For<IExecCommand>(), Substitute.For<IDockerComposeHelper>(), Substitute.For<IDevContainerHelper>());
        helper.GetRunningServiceContainerId("").Should().BeNull();
    }

    [Fact]
    public void ValidateComposeProjectConfig_Should_Accept_Valid_TopLevel_Name_And_Reject_ComposeProjectName_In_ContainerName()
    {
        using var temp = new TempDirectory();
        var validCompose = temp.WriteFile("valid.yml", "name: My_Project\nservices:\n  web:\n    image: nginx\n");
        var invalidCompose = temp.WriteFile("invalid.yml", "name: myproj\nservices:\n  web:\n    container_name: \"${COMPOSE_PROJECT_NAME}-web\"\n");

        var exec = Substitute.For<IExecCommand>();
        var compose = Substitute.For<IDockerComposeHelper>();
        var devContainer = Substitute.For<IDevContainerHelper>();
        var helper = new DockerHelper(exec, compose, devContainer);

        compose.GetFile().Returns(validCompose);
        helper.ValidateComposeProjectConfig().Should().BeTrue();
        helper.GetProjectName().Should().Be("my_project");

        compose.GetFile().Returns(invalidCompose);
        helper.ValidateComposeProjectConfig().Should().BeFalse();
        var act = () => helper.GetProjectName();
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void GetRunningServiceContainerId_Should_Try_ProjectLabel_Alias_ServiceLabel_And_Name_Fallbacks()
    {
        using var temp = new TempDirectory();
        var composeFile = temp.WriteFile("docker-compose.yml", "name: shop\nservices:\n  db:\n    container_name: shop-db\n");

        var exec = Substitute.For<IExecCommand>();
        var compose = Substitute.For<IDockerComposeHelper>();
        var devContainer = Substitute.For<IDevContainerHelper>();
        compose.GetFile().Returns(composeFile);
        compose.GetServices(composeFile).Returns(new Dictionary<string, Dictionary<string, string>>
        {
            ["db"] = new() { ["alias"] = "shop-db" }
        });

        var helper = new DockerHelper(exec, compose, devContainer);

        // 1. Match by project + service label
        exec.Exec(Arg.Is<string>(s => s.Contains("com.docker.compose.project=shop") && s.Contains("com.docker.compose.service=db")))
            .Returns("cid-label");
        helper.GetRunningServiceContainerId("db").Should().Be("cid-label");

        // 2. Fallback to alias
        exec.Exec(Arg.Is<string>(s => s.Contains("com.docker.compose.project=shop"))).Returns("");
        exec.Exec(Arg.Is<string>(s => s.Contains("name=^/shop-db$"))).Returns("cid-alias");
        helper.GetRunningServiceContainerId("db").Should().Be("cid-alias");

        // 3. Fallback to exact name
        exec.Exec(Arg.Is<string>(s => s.Contains("name=^/shop-db$"))).Returns("");
        exec.Exec(Arg.Is<string>(s => s.Contains("label=com.docker.compose.service=db"))).Returns("");
        exec.Exec(Arg.Is<string>(s => s.Contains("name=^/db$"))).Returns("cid-name");
        helper.GetRunningServiceContainerId("db").Should().Be("cid-name");
    }

    [Fact]
    public void DockerComposeHelper_ResolveComposePorts_Should_Generate_EnvFile_For_Placeholders()
    {
        using var temp = new TempDirectory();
        var composeFile = temp.WriteFile("docker-compose.yml",
            """
            services:
              mysql:
                ports:
                  - "${WEBDEV_MYSQL_PORT:-33060}:3306"
            """);

        var state = new ConfigState { AppConfig = new Configuration() };
        var generalConfig = new GeneralConfig(Substitute.For<IPathHelper>(), Substitute.For<IEnvironmentHelper>(), state);
        var exec = Substitute.For<IExecCommand>();
        exec.Exec(Arg.Any<string>()).Returns("");

        var helper = new DockerComposeHelper(generalConfig, exec, Substitute.For<IDebugOutputHelper>());
        var envFile = helper.ResolveComposePorts(composeFile);

        envFile.Should().NotBeNullOrEmpty();
        File.Exists(envFile!).Should().BeTrue();
        File.ReadAllText(envFile!).Should().Contain("WEBDEV_MYSQL_PORT=");
    }

    [Fact]
    public void DockerComposeHelper_GetServices_Should_Parse_Services_Alias_Image_And_VirtualHost()
    {
        using var temp = new TempDirectory();
        var composeFile = temp.WriteFile("docker-compose.yml",
            """
            services:
              web:
                container_name: custom-web
                image: nginx:alpine
                environment:
                  VIRTUAL_HOST: app.localhost
              db:
                image: mysql:8
            """);

        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var state = new ConfigState { AppConfig = new Configuration() };
        var generalConfig = new GeneralConfig(path, env, state);
        var exec = Substitute.For<IExecCommand>();
        var debug = Substitute.For<IDebugOutputHelper>();

        var helper = new DockerComposeHelper(generalConfig, exec, debug);
        var services = helper.GetServices(composeFile);

        services.Should().ContainKeys("web", "db");
        services["web"]["alias"].Should().Be("custom-web");
        services["web"]["image"].Should().Be("nginx:alpine");
        services["web"]["url"].Should().Be("app.localhost");
        services["db"]["alias"].Should().Be("db");
        services["db"]["image"].Should().Be("mysql:8");
    }

    [Theory]
    [InlineData("abc123", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void DockerComposeHelper_IsServiceStarted_Should_Check_Docker_Ps_Output(string output, bool expected)
    {
        var state = new ConfigState { AppConfig = new Configuration() };
        var generalConfig = new GeneralConfig(Substitute.For<IPathHelper>(), Substitute.For<IEnvironmentHelper>(), state);
        var exec = Substitute.For<IExecCommand>();
        exec.Exec("docker ps -q -f status=running -f name=^/web").Returns(output);

        var helper = new DockerComposeHelper(generalConfig, exec, Substitute.For<IDebugOutputHelper>());
        helper.IsServiceStarted("web").Should().Be(expected);
    }

    [Fact]
    public void DockerComposeHelper_ResolveComposePorts_Should_Return_Null_When_No_Port_Placeholders()
    {
        using var temp = new TempDirectory();
        var composeFile = temp.WriteFile("docker-compose.yml", "services:\n  web:\n    image: nginx\n");

        var state = new ConfigState { AppConfig = new Configuration() };
        var generalConfig = new GeneralConfig(Substitute.For<IPathHelper>(), Substitute.For<IEnvironmentHelper>(), state);
        var helper = new DockerComposeHelper(generalConfig, Substitute.For<IExecCommand>(), Substitute.For<IDebugOutputHelper>());

        helper.ResolveComposePorts(composeFile).Should().BeNull();
        helper.ResolveComposePorts(Path.Combine(temp.Path, "missing.yml")).Should().BeNull();
    }
}
